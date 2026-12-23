using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class GripCommitTests
{
    private static TrekCondition Air => new() { Medium = TraversalMedium.Gas, CeilingLevel = Fixed64.MaxValue };
    private static TrekCondition Floor => new()
    {
        Medium = TraversalMedium.Solid, GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
    };
    private static TrekRequest Grip => new() { IsRequestingClimb = true, Direction = Vector3d.Up, Speed = TrekSpeed.Fast };

    private class Resolver : IClimbAffordanceResolver
    {
        public ClimbAffordanceKind Kind = ClimbAffordanceKind.Ladder;
        public int? Id = 7;
        public Vector3d Anchor;
        public Vector3d? Exit;
        public bool Clear = true;
        public long Lifetime;
        public Action? OnResolve;

        public bool TryResolveClimbAffordance(TrekRequest request, TransitState state, out ClimbAffordanceSnapshot snapshot)
        {
            OnResolve?.Invoke();
            snapshot = new(Kind, Anchor, Vector3d.Backward, Vector3d.Up, Id,
                allowMantle: Clear, mantleTargetPosition: Exit, lifetime: Lifetime);
            return true;
        }
    }

    private sealed class ValidatingLedge : Resolver, IActiveMantleValidator
    {
        public ValidatingLedge()
        {
            Kind = ClimbAffordanceKind.Ledge;
            Lifetime = 41;
        }

        public int Checks;
        public ActiveMantleState Proposed;
        public Action<TransitState>? OnValidate;
        public bool Allowed = true;

        public bool TryValidateActiveMantle(TransitState currentState, ActiveMantleState activeMantle,
            out MantleValidationSnapshot snapshot)
        {
            Checks++;
            Proposed = activeMantle;
            OnValidate?.Invoke(currentState);
            snapshot = new MantleValidationSnapshot(Allowed);
            return true;
        }
    }

    private static NavMotor Create(TrailblazerWorldContext world, Resolver resolver)
    {
        world.SetFrameRate(16);
        var motor = new NavMotor(world, Air);
        var climb = motor.Handler.Climb!;
        climb.MaxClimbAcceleration = (Fixed64)16;
        climb.ClimbResolver = resolver;
        return motor;
    }

    private static Vector3d Prepare(NavMotor motor, TrekRequest request)
    {
        Assert.True(motor.Simulate(request, out var step, out _, out _));
        return step;
    }

    private static void Hold(TrailblazerWorldContext world, NavMotor motor)
    {
        world.Simulate();
        Prepare(motor, new TrekRequest { IsRequestingClimb = true });
        motor.LateSimulate(default, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.True(motor.IsClimbing);
    }

    [Theory]
    [InlineData(3, 4, 5)]
    [InlineData(1, 1, 1)]
    [InlineData(long.MaxValue, long.MaxValue, 7L << 32)]
    public void ClimbAccelerationBoundsMixedMomentumByTheAcceptedSpeed(long xRaw, long yRaw, long retainedRaw)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Create(world, new Resolver());
        world.SetFrameRate(1);
        var climb = motor.Handler.Climb!;
        climb.Speeds = TrekSpeeds.Uniform((Fixed64)8);
        climb.MaxClimbAcceleration = Fixed64.One;
        Hold(world, motor);

        // Even a host deflection too large to measure as a scalar is subject to Fast.
        motor.SetVelocity(new Vector3d(Fixed64.FromRaw(xRaw), Fixed64.FromRaw(yRaw), default));
        world.Simulate();
        var step = Prepare(motor, Grip);
        var speed = Fixed64.One + Fixed64.FromRaw(retainedRaw);
        Assert.Equal(Vector3d.Up * speed, step);
        motor.LateSimulate(step, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
    }

    [Theory]
    [InlineData(50_000)]
    [InlineData(1)]
    public void ClimbAccelerationBoundsEntryAndUsesClippedVelocityOnTheNextStep(int acceleration)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var resolver = new Resolver();
        var motor = Create(world, resolver);
        world.SetFrameRate(1);
        world.Forces.GravityForce = Fixed64.Zero;
        var climb = motor.Handler.Climb!;
        climb.Speeds = TrekSpeeds.Uniform((Fixed64)100_000);
        climb.MaxClimbAcceleration = (Fixed64)acceleration;

        world.Simulate();
        var step = Prepare(motor, Grip);
        Assert.Equal(Vector3d.Up * acceleration, step);
        var accepted = acceleration == 1 ? step - Vector3d.Up * Fixed64.FromRaw(64) : step * Fixed64.Half;
        motor.LateSimulate(accepted, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();

        world.Simulate();
        var request = Grip;
        request.Origin = resolver.Anchor = accepted;
        step = Prepare(motor, request);
        Assert.Equal(accepted + Vector3d.Up * acceleration, step);
        motor.LateSimulate(accepted + step, accepted, FixedQuaternion.Identity, Air);
        world.LateSimulate();
    }

    [Fact]
    public void AnonymousGripSurvivesHasteExpiringAndUsesTheNextOrderImmediately()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var resolver = new Resolver { Id = null };
        var motor = Create(world, resolver);
        var climb = motor.Handler.Climb!;
        climb.Speeds = new TrekSpeeds(Fixed64.One, Fixed64.Two, (Fixed64)3);
        climb.ClimbStartTolerance = Fixed64.Zero;
        climb.MaxClimbAcceleration = (Fixed64)512;
        motor.Handler.Move.Speeds = default;
        motor.SpeedMultiplier = Fixed64.Two;
        var input = Grip;
        input.Speed = TrekSpeed.Moderate;
        world.Simulate();
        var step = Prepare(motor, input);
        Assert.Equal(Vector3d.Up * Fixed64.Quarter, step);
        motor.LateSimulate(step, default, input.Rotation, Air);
        world.LateSimulate();

        resolver.Anchor = input.Origin = step;
        motor.SpeedMultiplier = Fixed64.Half;
        input.Speed = TrekSpeed.FromUnitsPerSecond(Fixed64.FromFraction(3, 2));
        world.Simulate();
        var next = Prepare(motor, input);
        Assert.True(motor.HasPendingClimb);
        Assert.Equal(Vector3d.Up * Fixed64.FromFraction(3, 64), next);
        motor.LateSimulate(step + next, step, input.Rotation, Air);
        world.LateSimulate();
    }

    [Fact]
    public void GripResolverCannotAbortOrCommitTheStepItIsPreparing()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var resolver = new Resolver();
        var motor = Create(world, resolver);
        resolver.OnResolve = () =>
        {
            Assert.Throws<InvalidOperationException>(motor.AbortTraversalFrame);
            Assert.Throws<InvalidOperationException>(() =>
                motor.LateSimulate(default, default, FixedQuaternion.Identity, Air));
        };

        Hold(world, motor);
    }

    [Fact]
    public void FirstMantleProposalRequiresTheResolverThatSuppliedTheNewExit()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var ledge = new ValidatingLedge { Allowed = false };
        var motor = Create(world, ledge);
        var climb = motor.Handler.Climb!;
        climb.ValidateActiveMantleWithHost = true;
        Hold(world, motor);
        Assert.Equal(0, ledge.Checks);
        var other = new ValidatingLedge();
        ledge.Exit = Vector3d.Up;
        ledge.Anchor = Vector3d.Right;
        ledge.OnResolve = () =>
        {
            climb.ClimbResolver = other;
            climb.ValidateActiveMantleWithHost = false;
        };
        ledge.OnValidate = state =>
        {
            Assert.Same(motor.CurrentState, state);
            Assert.False(climb.IsMantling);
            Assert.Null(climb.MantleTargetPosition);
        };
        world.Simulate();
        var step = Prepare(motor, Grip);
        Assert.Equal(1, ledge.Checks);
        Assert.Equal(0, other.Checks);
        Assert.Equal(ledge.Exit, ledge.Proposed.MantleTargetPosition);
        Assert.Equal(ledge.Anchor, ledge.Proposed.AttachmentPoint);
        Assert.Equal(ledge.Lifetime, ledge.Proposed.Lifetime);
        Assert.False(motor.HasPendingClimb);
        motor.LateSimulate(step, default, FixedQuaternion.Identity, Air);
        Assert.False(motor.IsClimbing);
        world.LateSimulate();
    }

    [Fact]
    public void ThrowingValidatorCannotPublishAnUnapprovedStep()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var ledge = new ValidatingLedge { Exit = Vector3d.Up };
        var motor = Create(world, ledge);
        var climb = motor.Handler.Climb!;
        climb.ValidateActiveMantleWithHost = true;
        Hold(world, motor);
        int starts = 0;
        motor.Events.OnStartMantle = () => starts++;
        var failure = new InvalidOperationException("Host clearance unavailable.");
        ledge.OnValidate = state =>
        {
            Assert.False(motor.Simulate(Grip, out _, out _, out _));
            Assert.Throws<InvalidOperationException>(motor.AbortTraversalFrame);
            Assert.Throws<InvalidOperationException>(() => motor.LateSimulate(default, default, FixedQuaternion.Identity, Air));
            Assert.Throws<InvalidOperationException>(() => climb.IsEnabled = false);
            throw failure;
        };

        world.Simulate();
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => Prepare(motor, Grip)));
        Assert.False(motor.TraversalInProgress);
        Assert.False(motor.HasPendingClimb);
        motor.LateSimulate(Vector3d.Up, default, FixedQuaternion.Identity, Floor);
        Assert.True(motor.IsInGas);
        Assert.True(motor.IsClimbing);
        Assert.False(climb.IsMantling);
        Assert.Equal(0, starts);
        ledge.OnValidate = null;
        var step = Prepare(motor, Grip);
        motor.LateSimulate(step, default, FixedQuaternion.Identity, Air);
        Assert.True(climb.IsMantling);
        Assert.Equal(1, starts);
        Assert.Equal(2, ledge.Checks);
        world.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RetunedAndRestoredMantleChecksIdentityAndPinnedExitBeforeCallingTheHost(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var exit = Vector3d.Up * Fixed64.FromFraction(1, 16);
        var motor = Create(world, new Resolver { Kind = ClimbAffordanceKind.Ledge, Exit = exit, Lifetime = 41 });
        Hold(world, motor);
        world.Simulate();
        Assert.Equal(exit, Prepare(motor, Grip));
        var halfway = exit / 2;
        motor.LateSimulate(halfway, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();

        var profile = LocomotionProfile.CreateDefault();
        profile.Climb!.ValidateActiveMantleWithHost = true;
        motor.SetLocomotionProfile(profile);
        Assert.True(motor.Handler.Climb!.IsMantling);
        var payload = SerializationUtility.SerializeRecord(motor, memoryPack);

        var ledge = new ValidatingLedge { Anchor = Vector3d.Left, Exit = exit, Allowed = false };
        var request = Grip;
        request.Origin = halfway;
        var events = new System.Collections.Generic.List<string>();
        motor.Events.OnClimbSlip = () => events.Add("slip");
        motor.Events.OnStopClimb = () => events.Add("stop");
        SerializationUtility.PopulateRecord(motor, payload, memoryPack);
        var restored = motor.Handler.Climb!;
        Assert.True(restored.ValidateActiveMantleWithHost);
        Assert.True(restored.IsMantling);
        Assert.Null(restored.ClimbResolver);
        restored.ClimbResolver = ledge;

        world.Simulate();
        ledge.Lifetime++;
        Prepare(motor, request);
        Assert.False(motor.HasPendingClimb);
        motor.AbortTraversalFrame();
        ledge.Lifetime--;
        ledge.Exit = exit + Vector3d.Up * Fixed64.MinIncrement;
        Prepare(motor, request);
        Assert.False(motor.HasPendingClimb);
        motor.AbortTraversalFrame();
        Assert.Equal(0, ledge.Checks);

        ledge.Exit = exit;
        Prepare(motor, request);
        Assert.False(motor.HasPendingClimb);
        Assert.Equal(1, ledge.Checks);
        Assert.Equal(ledge.Anchor, ledge.Proposed.AttachmentPoint);
        Assert.Equal(exit, ledge.Proposed.MantleTargetPosition);
        Assert.True(restored.IsMantling);
        Assert.Empty(events);
        motor.LateSimulate(halfway, halfway, FixedQuaternion.Identity, Air);
        Assert.False(motor.IsClimbing);
        Assert.Equal(new[] { "slip", "stop" }, events);
        world.LateSimulate();
    }

    [Fact]
    public void ClearingThePinnedExitPreventsRenewalEvenWhenTheSampleIsAtTheOrigin()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var ledge = new ValidatingLedge { Exit = Vector3d.Zero };
        var motor = Create(world, ledge);
        var climb = motor.Handler.Climb!;
        climb.ValidateActiveMantleWithHost = true;
        Hold(world, motor);
        world.Simulate();
        Prepare(motor, Grip);
        motor.LateSimulate(default, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.True(climb.IsMantling);

        climb.MantleTargetPosition = null;
        world.Simulate();
        Prepare(motor, Grip);
        Assert.False(motor.HasPendingClimb);
        motor.LateSimulate(default, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.False(motor.IsClimbing);
        Assert.Equal(1, ledge.Checks);
    }

    [Fact]
    public void RenewingBlockedClearanceUsesOneSamplePerStepWithoutAllocations()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var ledge = new ValidatingLedge { Exit = Vector3d.Up };
        var motor = Create(world, ledge);
        motor.Handler.Climb!.ValidateActiveMantleWithHost = true;
        Hold(world, motor);
        int samples = 0;
        ledge.OnResolve = () => samples++;
        void Block()
        {
            world.Simulate();
            motor.Simulate(Grip, out _, out _, out _);
            motor.LateSimulate(default, default, FixedQuaternion.Identity, Air);
            world.LateSimulate();
        }
        Block();
        Assert.Equal(0, AllocationTestUtility.MeasureAllocatedBytes(Block));
        Assert.True(motor.Handler.Climb.IsMantling);
        Assert.Equal(2, samples);
        Assert.Equal(2, ledge.Checks);
    }

    [Fact]
    public void TakingALadderGripSuppressesDeckCarryBeforeReleasingSupport()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Create(world, new Resolver { Anchor = Vector3d.Up });
        var deck = Floor;
        foreach (var offset in new[] { Vector3d.Zero, Vector3d.Right * Fixed64.Quarter })
        {
            deck.GroundState = new GroundCondition
            {
                SurfaceNormal = Vector3d.Up,
                Platform = new PlatformSnapshot(8, MockMotorAgentTestFactory.CreatePlatformTransform(offset, FixedQuaternion.Identity)),
                MotionTransferState = MotionTransfer.PermaLocked
            };
            motor.SyncTraversalState(deck);
        }

        world.Simulate();
        Assert.True(motor.Simulate(Grip, out var step, out var carry, out _));
        Assert.True(motor.HasPendingClimb);
        Assert.True(motor.IsGrounded);
        Assert.Equal(Vector3d.Zero, carry);
        motor.LateSimulate(step, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.True(motor.IsClimbing);
        Assert.False(motor.IsGrounded);
        Assert.False(motor.Handler.Platform.IsActive);
        Assert.Equal(deck, motor.CurrentState.PreviousState);
    }

    [Fact]
    public void ReplacingAnActiveGripPublishesOnlyTheActualLossAfterInstallation()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Create(world, new Resolver());
        Hold(world, motor);
        int stops = 0;
        motor.Events.OnStopClimb = () =>
        {
            Assert.False(motor.IsClimbing);
            Assert.False(motor.Handler.Has<ClimbLocomotion>());
            Assert.Throws<InvalidOperationException>(() => motor.Handler.Install(new ClimbLocomotion()));
            stops++;
        };

        motor.Handler.Replace(new ClimbLocomotion());
        Assert.True(motor.IsClimbing);
        Assert.Equal(0, stops);
        motor.SetLocomotionProfile(LocomotionProfile.CreateCoreOnly());
        Assert.Equal(1, stops);
        motor.SetLocomotionProfile(LocomotionProfile.CreateCoreOnly());
        Assert.Equal(1, stops);
    }

    [Fact]
    public void AbortedGripLeavesFlightUntouched()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Create(world, new Resolver { Anchor = Vector3d.Up });
        world.Simulate();
        Prepare(motor, new TrekRequest { IsRequestingFlight = true });
        motor.LateSimulate(default, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        int starts = 0;
        motor.Events.OnStartClimb = _ => starts++;
        world.Simulate();
        Assert.True(Prepare(motor, Grip).Y > Fixed64.Zero);
        motor.AbortTraversalFrame();
        Assert.True(motor.IsFlying);
        Assert.False(motor.IsClimbing);
        Assert.Equal(0, starts);
        world.LateSimulate();
    }

    [Fact]
    public void ReusingALadderIdForALedgeLosesTheOldGrip()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var resolver = new Resolver();
        var motor = Create(world, resolver);
        Hold(world, motor);
        resolver.Kind = ClimbAffordanceKind.Ledge;
        int slips = 0;
        motor.Events.OnClimbSlip = () => slips++;
        world.Simulate();
        var step = Prepare(motor, Grip);
        motor.LateSimulate(step, default, FixedQuaternion.Identity, Air);
        Assert.False(motor.IsClimbing);
        Assert.Equal(1, slips);
        world.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EarlyContactAndUnsupportedArrivalCannotFinishAMantle(bool early)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var target = Vector3d.Right * Fixed64.FromFraction(1, 16);
        var resolver = new ValidatingLedge { Exit = target };
        var motor = Create(world, resolver);
        motor.Handler.Climb!.ValidateActiveMantleWithHost = true;
        int stops = 0;
        motor.Events.OnStopClimb = () => stops++;
        Hold(world, motor);

        world.Simulate();
        var step = Prepare(motor, Grip);
        var accepted = early ? target / 2 : target;
        motor.LateSimulate(accepted, default, FixedQuaternion.Identity, early ? Floor : Air);
        Assert.True(motor.Handler.Climb!.IsMantling);
        Assert.Equal(0, stops);
        Assert.Equal(target, step);
        world.LateSimulate();

        world.Simulate();
        var retry = Grip;
        retry.Origin = accepted;
        Assert.Equal(target - accepted, Prepare(motor, retry));
        Assert.Equal(2, resolver.Checks);
        motor.LateSimulate(target, accepted, FixedQuaternion.Identity, Floor);
        Assert.False(motor.IsClimbing);
        Assert.Equal(1, stops);
        world.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RetunedAndRestoredGripsFollowMovingAnchorsButRejectReplacements(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var resolver = new Resolver { Lifetime = long.MaxValue };
        var motor = Create(world, resolver);
        Hold(world, motor);
        var old = motor.Handler.Climb!;
        var module = SerializationUtility.SerializeRecord(old, memoryPack);
        resolver.Anchor = Vector3d.Right * 8;
        world.Simulate();
        var step = Prepare(motor, Grip);
        Assert.Throws<InvalidOperationException>(() => old.IsEnabled = false);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(old, module, memoryPack));
        Assert.Equal(default, old.AttachmentPoint);
        motor.LateSimulate(step, default, FixedQuaternion.Identity, Air);
        Assert.Equal(resolver.Anchor, old.AttachmentPoint);
        world.LateSimulate();

        motor.SetLocomotionProfile(LocomotionProfile.CreateDefault());
        Assert.False(old.IsClimbing);
        Assert.True(motor.IsClimbing);
        Assert.Equal(Vector3d.Up, motor.Handler.Move.FrameVelocity);
        Assert.Equal(long.MaxValue, motor.Handler.Climb!.CreateActiveMantleState().Lifetime);
        var payload = SerializationUtility.SerializeRecord(motor, memoryPack);
        foreach (var changeKind in new[] { true, false })
        {
            var replay = new NavMotor(world, Air);
            SerializationUtility.PopulateRecord(replay, payload, memoryPack);
            Assert.True(replay.IsClimbing);
            Assert.Equal(long.MaxValue, replay.Handler.Climb!.Lifetime);
            Assert.Null(replay.Handler.Climb.ClimbResolver);
            replay.Handler.Climb.ClimbResolver = new Resolver
            {
                Kind = changeKind ? ClimbAffordanceKind.Ledge : ClimbAffordanceKind.Ladder,
                Lifetime = changeKind ? long.MaxValue : 0
            };
            int slips = 0;
            replay.Events.OnClimbSlip = () => slips++;
            world.Simulate();
            Prepare(replay, Grip);
            Assert.False(replay.HasPendingClimb);
            replay.AbortTraversalFrame();
            Assert.True(replay.IsClimbing);
            Assert.Equal(0, slips);
            Prepare(replay, Grip);
            replay.LateSimulate(step, step, FixedQuaternion.Identity, Air);
            Assert.Equal(1, slips);
            Assert.False(replay.IsClimbing);
            world.LateSimulate();
        }

        motor.Handler.Replace(new ClimbLocomotion { CanClimb = false });
        Assert.False(motor.IsClimbing);
        motor.Handler.Replace(new ClimbLocomotion { IsEnabled = false });
        Assert.False(motor.IsClimbing);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void IncompleteMantleCannotReplaceALiveGrip(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var resolver = new Resolver { Kind = ClimbAffordanceKind.Ledge, Exit = Vector3d.Up, Lifetime = 8 };
        var motor = Create(world, resolver);
        Hold(world, motor);
        world.Simulate();
        Prepare(motor, Grip);
        motor.LateSimulate(default, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        var climb = motor.Handler.Climb!;
        climb.ValidateActiveMantleWithHost = true;
        var direct = SerializationUtility.SerializeRecord(climb, memoryPack);
        var incomplete = SerializationUtility.RemovePayloadEntry(direct, memoryPack, "MantleTargetPosition");
        climb.Speeds = TrekSpeeds.Uniform((Fixed64)3);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(climb, incomplete, memoryPack));
        Assert.Equal((Fixed64)3, climb.Speeds.Fast);
        var active = climb.CreateActiveMantleState();
        Assert.Equal(Vector3d.Up, active.MantleTargetPosition);
        Assert.Equal(8, active.Lifetime);
        var payload = SerializationUtility.SerializeRecord(motor, memoryPack);
        foreach (var field in new[] { "Lifetime", "IsClimbing", "ActiveClimbKind", "ActiveAllowMantle",
            "MantleTargetPosition", "IsMantling", "ValidateActiveMantleWithHost" })
        {
            var broken = SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Handler", "Climb", field);
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(motor, broken, memoryPack));
            Assert.True(motor.Handler.Climb!.IsMantling);
            Assert.Same(resolver, motor.Handler.Climb.ClimbResolver);
        }
        var missing = SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Handler", "Climb");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(motor, missing, memoryPack));
        Assert.True(motor.Handler.Climb!.IsMantling);
    }

    [Fact]
    public void EarlyCarrierCannotTakeTheGripAndOnlyWalkableArrivalFinishes()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var target = Vector3d.Up * Fixed64.FromFraction(1, 16);
        var resolver = new Resolver { Kind = ClimbAffordanceKind.Ledge, Exit = target };
        var motor = Create(world, resolver);
        motor.Handler.Climb!.GravityCompensationWhileClimbing = Fixed64.Half;
        Hold(world, motor);
        var shelf = Floor;
        shelf.GroundState = new GroundCondition
        {
            SurfaceNormal = Vector3d.Up,
            Platform = new PlatformSnapshot(7, Fixed4x4.Identity),
            MotionTransferState = MotionTransfer.PermaTransfer
        };
        var steep = Floor;
        steep.GroundState = new GroundCondition { SurfaceNormal = new Vector3d(4, 1, 0).Normalized };
        var unknown = Floor;
        unknown.GroundState = null;
        var at = Vector3d.Zero;
        foreach (var support in new[] { shelf, steep, unknown, shelf })
        {
            world.Simulate();
            var request = Grip;
            request.Origin = at;
            Assert.Equal(target - at, Prepare(motor, request));
            var accepted = at == default ? target / 2 : target;
            motor.LateSimulate(accepted, at, FixedQuaternion.Identity, support);
            at = accepted;
            bool completed = at == target && support.GroundState?.SurfaceNormal == Vector3d.Up;
            Assert.Equal(completed, motor.Handler.Platform.IsActive);
            Assert.Equal(completed, motor.IsGrounded);
            Assert.Equal(!completed, motor.IsClimbing);
            if (support.GroundState?.SurfaceNormal == steep.GroundState?.SurfaceNormal)
            {
                Prepare(motor, default);
                Assert.False(motor.Handler.Slide!.IsSliding);
                motor.AbortTraversalFrame();
                Assert.False(motor.Handler.Slide.IsSliding);
                Assert.True(motor.IsClimbing);
            }
            world.LateSimulate();
        }
        Assert.False(motor.IsClimbing);
        Assert.True(motor.Handler.Platform.IsActive);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReplacingOrBlockingTheExitRejectsItBeforeTravel(bool replace)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var resolver = new Resolver { Kind = ClimbAffordanceKind.Ledge, Exit = Vector3d.Right };
        var motor = Create(world, resolver);
        Hold(world, motor);
        world.Simulate();
        Prepare(motor, Grip);
        motor.LateSimulate(default, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();

        resolver.Clear = replace;
        if (replace)
            resolver.Exit = Vector3d.Left;
        world.Simulate();
        Assert.Equal(Fixed64.Zero, Prepare(motor, Grip).X);
        Assert.False(motor.HasPendingClimb);
        motor.LateSimulate(default, default, FixedQuaternion.Identity, Air);
        Assert.False(motor.IsClimbing);
        world.LateSimulate();
    }

    [Fact]
    public void RetuningTheClimbPaceCanPauseAndResumeAPinnedExit()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Create(world, new Resolver { Kind = ClimbAffordanceKind.Ledge, Exit = Vector3d.Up });
        var climb = motor.Handler.Climb!;
        Hold(world, motor);
        world.Simulate();
        Prepare(motor, Grip);
        motor.LateSimulate(default, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.True(climb.IsMantling);

        var request = Grip;
        request.Speed = TrekSpeed.Stationary;
        var pace = climb.Speeds;
        climb.Speeds = default;
        world.Simulate();
        Assert.Equal(default, Prepare(motor, request));
        motor.LateSimulate(default, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.True(climb.IsMantling);

        climb.Speeds = pace;
        world.Simulate();
        var step = Prepare(motor, request);
        Assert.True(step.Y > Fixed64.Zero);
        motor.LateSimulate(step, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
    }

    [Fact]
    public void ClimbAcceleratesFromAcceptedProgressAndRestartsAfterABlock()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Create(world, new Resolver());
        motor.Handler.Climb!.MaxClimbAcceleration = (Fixed64)8;
        world.SetFrameRate(32);
        var at = Vector3d.Zero;
        foreach (int expected in new[] { 1, 2, 3, 4, 1 })
        {
            world.Simulate();
            var request = Grip;
            request.Origin = at;
            var step = Prepare(motor, request);
            Assert.Equal(Vector3d.Up * Fixed64.FromFraction(expected, 128), step);
            var accepted = expected == 4 ? at : at + step;
            motor.LateSimulate(accepted, at, FixedQuaternion.Identity, Air);
            at = accepted;
            world.LateSimulate();
        }
    }

    [Theory]
    [InlineData(1, 1, 1, 0)]
    [InlineData(0, 1, 1, 1)]
    [InlineData(0, 3, -4, 2)]
    public void MinuteMantleStepsAdvanceAlongTheDominantAxis(int x, int y, int z, int axis)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var unit = Fixed64.MinIncrement;
        var target = new Vector3d(x, y, z) * unit;
        var motor = Create(world, new Resolver { Kind = ClimbAffordanceKind.Ledge, Exit = target });
        Hold(world, motor);
        var climb = motor.Handler.Climb!;
        world.Simulate();
        climb.Speeds = TrekSpeeds.Uniform(Fixed64.Zero);
        Assert.Equal(default, Prepare(motor, Grip));
        motor.AbortTraversalFrame();
        climb.Speeds = TrekSpeeds.Uniform(unit);
        climb.MaxClimbAcceleration = Fixed64.Zero;
        Assert.Equal(default, Prepare(motor, Grip));
        motor.AbortTraversalFrame();
        climb.MaxClimbAcceleration = Fixed64.One;
        var step = Prepare(motor, Grip);
        var direction = axis == 0 ? Vector3d.Right : axis == 1 ? Vector3d.Up : new Vector3d(0, 0, -1);
        Assert.Equal(direction * unit, step);
        motor.LateSimulate(step, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
    }

    [Fact]
    public void OnlyAnEnabledModuleAndUsableSampleCanProposeAGrip()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var resolver = new Resolver { Kind = ClimbAffordanceKind.None };
        var motor = Create(world, resolver);
        var climb = motor.Handler.Climb!;
        world.Simulate();
        void Reject()
        {
            Prepare(motor, Grip);
            Assert.False(motor.HasPendingClimb);
            motor.AbortTraversalFrame();
        }

        Reject();
        resolver.Kind = ClimbAffordanceKind.Surface;
        climb.CanClimb = false;
        Reject();
        climb.CanClimb = true;
        climb.IsEnabled = false;
        Reject();
        climb.IsEnabled = true;
        motor.SyncTraversalState(new TrekCondition { Medium = TraversalMedium.Unknown });
        Reject();
        motor.SyncTraversalState(new TrekCondition { Medium = TraversalMedium.Liquid });
        Reject();
        motor.SyncTraversalState(Air);
        climb.AllowLateralTraverse = false;
        var side = Grip;
        side.Direction = Vector3d.Right;
        Assert.Equal(default, Prepare(motor, side));
        Assert.True(motor.HasPendingClimb);
        motor.LateSimulate(default, default, FixedQuaternion.Identity, Air);
        resolver.Id = null;
        Reject();
        motor.Handler.Replace(new ClimbLocomotion { IsEnabled = false });
        Reject();
        var core = new NavMotor(world, Air, LocomotionProfile.CreateCoreOnly());
        Prepare(core, Grip);
        Assert.False(core.HasPendingClimb);
        core.AbortTraversalFrame();
        core.Handler.Install(new ClimbLocomotion());
        Assert.False(core.IsClimbing);
        world.LateSimulate();
    }

    [Fact]
    public void UnrepresentableExitCanBeCorrectedAndRetried()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var resolver = new Resolver { Kind = ClimbAffordanceKind.Ledge, Exit = new Vector3d(Fixed64.MaxValue, Fixed64.MaxValue, default) };
        var motor = Create(world, resolver);
        Hold(world, motor);
        world.Simulate();
        Assert.Throws<OverflowException>(() => Prepare(motor, Grip));
        var request = Grip;
        request.Origin = Vector3d.Left;
        Assert.Throws<OverflowException>(() => Prepare(motor, request));
        Assert.False(motor.TraversalInProgress);
        Assert.True(motor.IsClimbing);
        resolver.Exit = default(Vector3d);
        Prepare(motor, Grip);
        motor.LateSimulate(default, default, FixedQuaternion.Identity, Floor);
        Assert.False(motor.IsClimbing);
        world.LateSimulate();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GrabbingAfterALaunchCannotLeaveASpentJumpOrStartCooldown(bool wet)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Create(world, new Resolver());
        motor.Handler.Jump!.MaxJumpCount = 2;
        motor.SyncTraversalState(Floor);
        world.Simulate();
        var rise = Prepare(motor, new TrekRequest { IsRequestingJump = true, IsHoldingJump = true });
        motor.LateSimulate(rise, default, FixedQuaternion.Identity, Air);
        Assert.True(motor.IsJumping);
        world.LateSimulate();

        world.Simulate();
        int starts = 0;
        motor.Events.OnStartClimb = _ => starts++;
        Prepare(motor, Grip);
        motor.LateSimulate(rise, rise, FixedQuaternion.Identity, wet
            ? new TrekCondition { Medium = TraversalMedium.Liquid } : Air);
        Assert.Equal(!wet, motor.IsClimbing);
        Assert.Equal(wet ? 0 : 1, starts);
        Assert.False(motor.IsJumping);
        Assert.False(motor.Handler.Jump!.IsCoolingDown);
        Assert.Equal(0, motor.Handler.JumpCount);
        world.LateSimulate();
    }
}
