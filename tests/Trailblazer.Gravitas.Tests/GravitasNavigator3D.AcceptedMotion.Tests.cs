using System;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Spatial;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed class GravitasNavigator3DAcceptedMotionTests
{
    [Fact]
    public void ParentRoundingCanLandAnIntermediateProposalExactlyOnTheGoal()
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false);
        var close = new FixedQuaternion(default, Fixed64.FromRaw(1), default, Fixed64.One);
        using var actor = world.CreateActor(rotation: FixedQuaternion.FromDirection(Vector3d.Right), modules: NavigatorModules.Turning);
        var turn = actor.Navigator.Turning!;
        turn.Settings = TurnSettings.Immediate;
        turn.RequestTurnDirection(actor.Navigator.Forward, Vector3d.Forward);
        world.Prepare(actor);
        actor.Body.RotationTransform.LocalRotation = close;
        world.Resolve(actor);
        Assert.False(turn.TargetReached);
        var parent = new FixedTransform(Vector3d.Zero,
            new FixedQuaternion(Fixed64.Half, Fixed64.Half, Fixed64.Half, Fixed64.Half), Vector3d.One);
        Assert.True(actor.Body.RotationTransform.TrySetParentKeepingWorld(parent));
        turn.Settings = TurnSettings.AngularSpeed(Fixed64.Zero);
        Assert.Equal(close, actor.Navigator.Rotation);
        world.Step(actor);
        Assert.Equal(FixedQuaternion.Identity, actor.Body.Rotation);
        Assert.Equal(actor.Body.Rotation, actor.Navigator.Rotation);
        Assert.True(turn.TargetReached);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ParentedTurnAcceptsTheRepresentedWorldRotationBeforeItsSuccessor(bool carrier)
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false);
        using var actor = world.CreateActor(rotation: FixedQuaternion.Identity, modules: NavigatorModules.Turning);
        var parent = new FixedTransform(Vector3d.Zero,
            FixedQuaternion.FromDirection(Vector3d.Right + Vector3d.Forward), Vector3d.One);
        var transform = actor.Body.RotationTransform;
        Assert.True(transform.TrySetParentKeepingWorld(parent));
        var navigator = actor.Navigator;
        var turn = navigator.Turning!;
        turn.Settings = TurnSettings.Immediate;
        turn.RetargetTurnDirection(navigator.Forward, Vector3d.Right);
        turn.RequestTurnDirection(navigator.Forward, Vector3d.Left);

        // Both a rotating deck and a host correction can land within alignment
        // tolerance without actually accepting the voluntary world goal.
        var nudge = new FixedQuaternion(default, Fixed64.FromRaw(32), default, Fixed64.One);
        if (carrier)
            navigator.ApplyRotationDelta(nudge);
        world.Prepare(actor);
        if (!carrier)
            transform.LocalRotation *= nudge;
        world.Resolve(actor);
        Assert.True(NavTurning.IsAligned(navigator.Forward, Vector3d.Right));
        Assert.False(turn.TargetReached);
        Assert.True(turn.HasPendingTurn);

        if (carrier)
            navigator.ApplyRotationDelta(-FixedQuaternion.Identity);
        world.Prepare(actor);
        // Converting to local space and back rounds a few low bits of this quarter turn.
        var represented = transform.WorldRotation;
        Assert.NotEqual(turn.TargetRotation, represented);
        world.Resolve(actor);
        Assert.Equal(represented, actor.Body.Rotation);
        Assert.Equal(actor.Body.Rotation, navigator.Rotation);
        Assert.True(NavTurning.IsAligned(navigator.Forward, Vector3d.Right));
        Assert.True(turn.TargetReached);
        Assert.True(turn.HasPendingTurn);

        world.Step(actor);
        Assert.True(NavTurning.IsAligned(navigator.Forward, Vector3d.Left));
        Assert.True(turn.TargetReached);
        Assert.False(turn.HasPendingTurn);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RejectedFinalTurnRetriesBeforeStartingItsSuccessor(bool memoryPack)
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        using var actor = fixture.CreateActor(rotation: FixedQuaternion.Identity);
        var navigator = actor.Navigator;
        var turn = navigator.Turning!;
        var right = FixedQuaternion.FromDirection(Vector3d.Right);
        turn.RetargetTurnDirection(navigator.Forward, Vector3d.Right, Fixed64.One);
        turn.RequestTurnDirection(navigator.Forward, Vector3d.Left, Fixed64.One);
        navigator.AddPositionDelta(Vector3d.Right / 8);

        fixture.Prepare(actor);
        Assert.Equal(right, actor.Body.RotationTransform.WorldRotation);
        Assert.Equal(FixedQuaternion.Identity, navigator.Rotation);
        Assert.Equal(Vector3d.Forward, navigator.Forward);
        Assert.False(turn.TargetReached);
        Assert.True(turn.HasPendingTurn);
        // The host locks orientation but allows travel.
        actor.Body.RotationTransform.LocalRotation = FixedQuaternion.Identity;
        fixture.Resolve(actor);
        Assert.Equal(fixture.StartRoot + Vector3d.Right / 8, navigator.Position);
        Assert.Equal(FixedQuaternion.Identity, actor.Body.Rotation);
        Assert.Equal(actor.Body.Rotation, navigator.Rotation);
        Assert.Equal(Vector3d.Forward, navigator.Forward);
        Assert.False(turn.TargetReached);
        Assert.True(turn.HasPendingTurn);

        using var replay = new GravitasNavigatorScenarioFixture(addWall: false);
        replay.Step();
        using var restored = replay.CreateActor(navigator.Position, FixedQuaternion.Identity);
        GravitasRecordSnapshot.Load(restored.Body, GravitasRecordSnapshot.Save(actor.Body, memoryPack));
        GravitasRecordSnapshot.Load(restored.Navigator, GravitasRecordSnapshot.Save(navigator, memoryPack));

        fixture.Step(actor);
        replay.Step(restored);
        Assert.Equal(right, navigator.Rotation);
        Assert.Equal(right, restored.Navigator.Rotation);
        Assert.True(turn.TargetReached);
        Assert.True(turn.HasPendingTurn);
        Assert.True(restored.Navigator.Turning!.HasPendingTurn);
        fixture.Step(actor);
        replay.Step(restored);
        Assert.Equal(FixedQuaternion.FromDirection(Vector3d.Left), navigator.Rotation);
        Assert.Equal(navigator.Rotation, restored.Navigator.Rotation);
        Assert.False(turn.HasPendingTurn);
        Assert.False(restored.Navigator.Turning.HasPendingTurn);
    }

    [Fact]
    public void EquivalentResolvedRotationDoesNotSignalACollision()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        using var actor = fixture.CreateActor(rotation: FixedQuaternion.Identity);
        var navigator = actor.Navigator;
        var turn = navigator.Turning!;
        int checks = 0;
        turn.CanTurnOnCollision = () => { checks++; return true; };
        turn.Settings = TurnSettings.Immediate;
        turn.RequestTurnDirection(Vector3d.Forward, Vector3d.Right);
        navigator.AddPositionDelta(Vector3d.Forward / 8);
        fixture.Prepare(actor);
        var requested = actor.Body.RotationTransform.WorldRotation;
        actor.Body.RotationTransform.LocalRotation = -requested;
        fixture.Resolve(actor);
        Assert.Equal(-requested, navigator.Rotation);
        Assert.True(turn.TargetReached);
        fixture.Step(actor);
        Assert.Equal(0, checks);
        Assert.False(turn.HasPendingTurn);
    }

    [Fact]
    public void AngularSpeedTracksStandaloneProposalsFromTheResolvedPose()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        using var actor = fixture.CreateActor(rotation: FixedQuaternion.Identity);
        var navigator = actor.Navigator;
        var turning = navigator.Turning!;
        var control = new NavTurning(fixture.Trailblazer, Fixed64.One);
        control.Settings = turning.Settings = TurnSettings.AngularSpeed(Fixed64.TwoPi * 4);
        control.RequestTurnDirection(Vector3d.Forward, Vector3d.Right);
        turning.RequestTurnDirection(Vector3d.Forward, Vector3d.Right);

        for (int frame = 0; frame < 4; frame++)
        {
            var pose = navigator.Rotation;
            fixture.Prepare(actor);
            var expected = control.Simulate(default, default, navigator.Forward, pose);
            Assert.Equal(expected, actor.Body.RotationTransform.WorldRotation);
            if (frame == 0)
                actor.Body.RotationTransform.LocalRotation = pose;
            fixture.Resolve(actor);
            control.LateSimulate(actor.Body.Rotation);
            Assert.Equal(actor.Body.Rotation, navigator.Rotation);
            Assert.Equal(control.TargetReached, turning.TargetReached);
            if (frame == 0)
                Assert.False(turning.TargetReached);
        }
        Assert.True(turning.TargetReached);
        Assert.Equal(FixedQuaternion.FromDirection(Vector3d.Right), navigator.Rotation);
    }

    [Fact]
    public void AcceptedAscentShouldLeaveNearbyFloorInsideProbeRange()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        var profile = new NavigationAgentProfile(fixture.Profile.Shape, default, default,
            TraversalMedia.Solid | TraversalMedia.Gas, TraversalCapability.Jump);
        using var actor = fixture.CreateActor(profile: profile);
        var motor = actor.Navigator.Motor!;
        motor.Handler.Forces.GravityForce = (Fixed64)8;
        motor.Handler.Jump!.BaseJumpHeight = Fixed64.One;
        actor.Navigator.ApplyInputTrekRequest(isRequestingJump: true);

        fixture.Step(actor);
        Assert.Equal(fixture.StartRoot + Vector3d.Up / 8, actor.Navigator.Position);
        Assert.Equal(TraversalMedium.Gas, motor.CurrentState.Medium);
        Assert.Equal(1, motor.Handler.Jump.JumpCount);
        fixture.Step(actor);
        Assert.Equal(TraversalMedium.Gas, motor.CurrentState.Medium);
        Assert.Equal(1, motor.Handler.Jump.JumpCount);
    }

    [Fact]
    public void RisingPlatformMatchingTheProposedJumpKeepsTheRiderGrounded()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        var profile = new NavigationAgentProfile(fixture.Profile.Shape, default, default,
            TraversalMedia.Solid | TraversalMedia.Gas, TraversalCapability.Jump);
        using var actor = fixture.CreateActor(profile: profile, carrierIdResolver: _ => 71);
        var motor = actor.Navigator.Motor!;
        motor.Handler.Forces.GravityForce = (Fixed64)8;
        motor.Handler.Jump!.BaseJumpHeight = Fixed64.One;
        fixture.SupportTransform!.LocalPosition += Vector3d.Up / 8;
        actor.Navigator.ApplyInputTrekRequest(isRequestingJump: true);
        fixture.Step(actor);
        Assert.Equal(fixture.StartRoot + Vector3d.Up / 8, actor.Navigator.Position);
        Assert.Equal(actor.Navigator.FootPosition.Y, motor.CurrentState.SurfaceLevel);
        Assert.Equal(TraversalMedium.Solid, motor.CurrentState.Medium);
        Assert.Equal(71, motor.Handler.Platform.ActivePlatform!.Value.Id);
        Assert.Equal(0, motor.Handler.Jump.JumpCount);
    }

    [Fact]
    public void WallClippingRetainsOpposingVerticalMotionOfAnAcceptedLaunch()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(wallCenterX: Fixed64.FromFraction(5, 8));
        var profile = new NavigationAgentProfile(fixture.Profile.Shape, default, default,
            TraversalMedia.Solid | TraversalMedia.Gas, TraversalCapability.Jump);
        using var actor = fixture.CreateActor(profile: profile);
        var motor = actor.Navigator.Motor!;
        motor.Handler.Forces.GravityForce = (Fixed64)8;
        motor.Handler.Jump!.BaseJumpHeight = Fixed64.One;
        actor.Navigator.AddPositionDelta(Vector3d.Right / 8 + Vector3d.Down / 8);
        actor.Navigator.ApplyInputTrekRequest(isRequestingJump: true);
        fixture.Step(actor);
        Assert.Equal(fixture.StartRoot + Vector3d.Right / 8, actor.NavigatorRequestedPosition);
        Assert.Equal(fixture.StartRoot, actor.Body.Position3d);
        Assert.Equal(TraversalMedium.Gas, motor.CurrentState.Medium);
        Assert.Equal(1, motor.Handler.Jump.JumpCount);
    }

    [Fact]
    public void ThrowingFallSubscriberLeavesTheAdapterReadyForTheNextStep()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        using var actor = fixture.CreateActor();
        var navigator = actor.Navigator;
        navigator.SetAirborne(surfaceLevel: Fixed64.Zero, updateMotorState: true);
        navigator.Motor!.Handler.Forces.GravityForce = (Fixed64)8;
        var failure = new InvalidOperationException("Fall subscriber failed.");
        navigator.Motor.Events.OnStartFall = () => throw failure;
        fixture.Prepare(actor);
        fixture.Gravitas.LateSimulate();
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(navigator.LateSimulate));
        fixture.Trailblazer.LateSimulate();
        Assert.False(navigator.Motor.TraversalInProgress);
        Assert.True(navigator.Motor.IsFalling);
        Assert.Equal(actor.Body.Position3d, navigator.Position);
        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
        fixture.Step(actor);
    }

    [Fact]
    public void ThrowingJumpCallbackCannotRecommitOrLeaveTheAdapterPrepared()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        var profile = new NavigationAgentProfile(fixture.Profile.Shape, default, default,
            TraversalMedia.Solid | TraversalMedia.Gas, TraversalCapability.Jump);
        using var actor = fixture.CreateActor(profile: profile);
        var navigator = actor.Navigator;
        var motor = navigator.Motor!;
        motor.Handler.Forces.GravityForce = (Fixed64)8;
        motor.Handler.Jump!.BaseJumpHeight = Fixed64.One;
        motor.Handler.Jump.MaxJumpCount = 2;
        int starts = 0;
        var failure = new InvalidOperationException("Jump subscriber failed.");
        navigator.Turning!.RetargetTurnDirection(navigator.Forward, Vector3d.Forward, Fixed64.One);
        motor.Events.OnStartJump = _ =>
        {
            starts++;
            Assert.Equal(1, motor.Handler.Jump.JumpCount);
            Assert.Equal(actor.Body.Position3d, navigator.Position);
            Assert.Equal(FixedQuaternion.Identity, navigator.Rotation);
            Assert.Equal(Vector3d.Forward, navigator.Forward);
            Assert.True(navigator.Turning.TargetReached);
            Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
            Assert.Throws<InvalidOperationException>(navigator.AbortFrameMotion);
            throw failure;
        };

        navigator.ApplyInputTrekRequest(isRequestingJump: true);
        fixture.Prepare(actor);
        fixture.Gravitas.LateSimulate();
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(navigator.LateSimulate));
        fixture.Trailblazer.LateSimulate();
        Assert.Equal(fixture.StartRoot + Vector3d.Up / 8, navigator.Position);
        Assert.Equal(fixture.Trailblazer.FrameCount, navigator.LastCommittedCell!.Value.SimulationFrame);
        Assert.False(motor.TraversalInProgress);
        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);

        // A stale manual request would spend the second launch on this step.
        fixture.Step(actor);
        Assert.Equal(1, starts);
        Assert.Equal(1, motor.Handler.Jump.JumpCount);
        Assert.False(motor.Handler.Jump.IsHoldingJump);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void SharedJumpBatchSpendsOnlyTheFreeLaunchAndRetriesAfterCeilingRemoval(bool memoryPack)
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        Assert.Equal(-Fixed64.Half, fixture.StartFoot.Y);
        var profile = new NavigationAgentProfile(fixture.Profile.Shape, default, default,
            TraversalMedia.Solid | TraversalMedia.Gas, TraversalCapability.Jump);
        using var blocked = fixture.CreateActor(profile: profile);
        using var free = fixture.CreateActor(fixture.EndRoot, profile: profile);
        var ceiling = fixture.AddBox(fixture.StartRoot + Vector3d.Up, Vector3d.One);
        var blockedMotor = blocked.Navigator.Motor!;
        var freeMotor = free.Navigator.Motor!;
        blockedMotor.Handler.Forces.GravityForce = freeMotor.Handler.Forces.GravityForce = (Fixed64)32;
        blockedMotor.Handler.Jump!.BaseJumpHeight = freeMotor.Handler.Jump!.BaseJumpHeight = Fixed64.FromFraction(25, 4);
        int blockedStarts = 0, freeStarts = 0;
        blockedMotor.Events.OnStartJump = _ => blockedStarts++;
        freeMotor.Events.OnStartJump = _ => freeStarts++;
        // This opposing host correction is also blocked. Subtracting the unaccepted
        // correction from a stationary body would manufacture an upward launch.
        var correction = Vector3d.Down / 8;
        blocked.Navigator.AddPositionDelta(correction);
        blocked.Navigator.ApplyInputTrekRequest(isRequestingJump: true);
        free.Navigator.ApplyInputTrekRequest(isRequestingJump: true);
        fixture.Prepare(blocked, free);
        var rise = Vector3d.Up * Fixed64.FromFraction(5, 8);
        Assert.Equal(fixture.StartRoot + rise + correction, blocked.NavigatorRequestedPosition);
        Assert.Equal(fixture.EndRoot + rise, free.NavigatorRequestedPosition);
        Assert.Equal(0, blockedStarts + freeStarts);

        fixture.Resolve(blocked, free);
        Assert.Equal(fixture.StartRoot, blocked.Body.Position3d);
        Assert.Equal(blocked.Body.Position3d, blocked.Navigator.Position);
        Assert.Equal(new VoxelIndex(4, 4, 4), blocked.Navigator.LastCommittedCell!.Value.Address.Index);
        Assert.Equal(0, blockedMotor.Handler.Jump.JumpCount);
        Assert.Equal(0, blockedStarts);
        Assert.Equal(fixture.EndRoot + rise, free.Body.Position3d);
        Assert.Equal(free.Body.Position3d, free.Navigator.Position);
        Assert.Equal(NavigationSupportStatus.NoSupport, free.Navigator.SupportStatus);
        Assert.Null(free.Navigator.LastCommittedCell);
        Assert.Equal(1, freeMotor.Handler.Jump.JumpCount);
        Assert.Equal(1, freeStarts);

        // Resume at the same clock step with the ceiling gone. Only the blocked actor presses again.
        using var replay = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        replay.Step();
        using var retry = replay.CreateActor(profile: profile);
        using var rising = replay.CreateActor(free.Body.Position3d, profile: profile);
        Restore(blocked, retry);
        Restore(free, rising);
        retry.Navigator.ApplyInputTrekRequest(isRequestingJump: true);
        replay.Step(retry, rising);

        ceiling.Deactivate();
        blocked.Navigator.ApplyInputTrekRequest(isRequestingJump: true);
        fixture.Step(blocked, free);
        Assert.Equal(fixture.StartRoot + rise, blocked.Body.Position3d);
        Assert.Equal(blocked.Body.Position3d, blocked.Navigator.Position);
        Assert.Null(blocked.Navigator.LastCommittedCell);
        Assert.Equal(1, blockedMotor.Handler.Jump.JumpCount);
        Assert.Equal(1, blockedStarts);
        Assert.Equal(1, freeStarts);
        AssertSameMotion(blocked, retry);
        AssertSameMotion(free, rising);

        void Restore(GravitasNavigatorActor source, GravitasNavigatorActor target)
        {
            GravitasRecordSnapshot.Load(target.Body, GravitasRecordSnapshot.Save(source.Body, memoryPack));
            GravitasRecordSnapshot.Load(target.Navigator, GravitasRecordSnapshot.Save(source.Navigator, memoryPack));
        }

        static void AssertSameMotion(GravitasNavigatorActor source, GravitasNavigatorActor target)
        {
            Assert.Equal(source.NavigatorRequestedPosition, target.NavigatorRequestedPosition);
            Assert.Equal(source.Body.Position3d, target.Body.Position3d);
            Assert.Equal(source.Navigator.Position, target.Navigator.Position);
            Assert.Equal(source.Navigator.Velocity, target.Navigator.Velocity);
            Assert.Equal(source.Navigator.LastCommittedCell, target.Navigator.LastCommittedCell);
            Assert.Equal(source.Navigator.Motor!.Handler.Jump!.JumpCount, target.Navigator.Motor!.Handler.Jump!.JumpCount);
        }
    }

    [Fact]
    public void UnrepresentableRotationComposition_ShouldRejectBeforePublishingHostPose()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        var tiny = new FixedQuaternion(Fixed64.Zero, Fixed64.Zero, Fixed64.Zero, Fixed64.MinIncrement);
        using GravitasNavigatorActor actor = fixture.CreateActor(rotation: tiny);
        Vector3d position = actor.Body.PositionTransform.WorldPosition;
        Vector3d lastPosition = actor.Navigator.LastPosition;
        FixedQuaternion rotation = actor.Body.PositionTransform.WorldRotation;
        actor.Navigator.AddPositionDelta(Vector3d.Right);
        actor.Navigator.ApplyRotationDelta(tiny);

        Assert.Throws<InvalidOperationException>(() => actor.Navigator.Simulate());
        Assert.False(actor.Navigator.Motor!.TraversalInProgress);
        Assert.Equal(lastPosition, actor.Navigator.LastPosition);
        actor.Navigator.ClearSupportQueryBudget();
        actor.Body.PositionTransform.WorldPosition.Should().Be(position);
        actor.Body.PositionTransform.WorldRotation.Should().Be(rotation);
    }

    [Fact]
    public void UnobstructedMotion_ShouldCommitTheCompleteResolvedPath()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        using GravitasNavigatorActor actor = fixture.CreateActor();
        actor.Navigator.ApplyGuidedTrekRequest(fixture.CreateQuery(), TrekSpeed.Fast);

        for (int frame = 0; frame < 128; frame++)
        {
            fixture.Step(actor);
            actor.Navigator.Position.Should().Be(actor.Body.Position3d);
        }

        Vector3d endRoot = fixture.EndFoot + Vector3d.Up * Fixed64.Half;
        actor.Navigator.Position.Should().Be(endRoot);
        actor.Navigator.Velocity.Should().Be(new Vector3d(Fixed64.Half, Fixed64.Zero, Fixed64.Zero));
        actor.Navigator.LastCommittedCell!.Value.Address.Should().Be(
            new NavigationCellAddress("gravitas-wall", new VoxelIndex(6, 4, 4)));
    }

    [Fact]
    public void FullyBlockedMotion_ShouldCommitNoDisplacement()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(
            wallCenterX: Fixed64.FromFraction(5, 8));
        using GravitasNavigatorActor actor = fixture.CreateActor();
        actor.Navigator.ApplyGuidedTrekRequest(fixture.CreateQuery(), TrekSpeed.Fast);
        actor.Navigator.Turning!.RetargetTurnDirection(actor.Navigator.Forward, Vector3d.Forward, Fixed64.One);

        fixture.Step(actor);

        actor.Body.Position3d.Should().Be(fixture.StartRoot);
        actor.Navigator.Position.Should().Be(fixture.StartRoot);
        actor.Navigator.LastPosition.Should().Be(fixture.StartRoot);
        actor.Navigator.Velocity.Should().Be(Vector3d.Zero);
        actor.Navigator.Rotation.Should().Be(FixedQuaternion.Identity);
        actor.Navigator.Turning.TargetReached.Should().BeTrue();
        actor.Navigator.LastCommittedCell!.Value.Address.Should().Be(
            new NavigationCellAddress("gravitas-wall", new VoxelIndex(4, 4, 4)));
        actor.Navigator.Motor!.TraversalInProgress.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WallCollision_ShouldCommitOnlyThePoseAcceptedByGravitas(bool crossScanCells)
    {
        // The wall allows entry into voxel 5 but stops the walker short of the goal in voxel 6.
        var layout = crossScanCells ? new GridLayout(new GridDimensions(5, 3, 8)) : GridLayout.Default;
        using var fixture = new GravitasNavigatorScenarioFixture(layout: layout);
        using GravitasNavigatorActor actor = fixture.CreateActor();
        actor.Navigator.ApplyGuidedTrekRequest(fixture.CreateQuery(), TrekSpeed.Fast);

        actor.Body.Position3d.Should().Be(fixture.StartRoot);
        actor.Navigator.Position.Should().Be(fixture.StartRoot);
        int firstDivergence = -1;
        Vector3d firstRequested = Vector3d.Zero;
        Vector3d firstAccepted = Vector3d.Zero;
        for (int frame = 0; frame < 120; frame++)
        {
            fixture.Prepare(actor);
            Vector3d requested = actor.Body.PositionTransform.LocalPosition;
            fixture.Resolve(actor);
            if (firstDivergence < 0 && requested != actor.Body.Position3d)
            {
                firstDivergence = frame;
                firstRequested = requested;
                firstAccepted = actor.Body.Position3d;
            }

            actor.Navigator.Position.Should().Be(actor.Body.Position3d);
            actor.Navigator.Rotation.Should().Be(actor.Body.Rotation);
        }

        firstDivergence.Should().Be(88, "requested {0} but Gravitas accepted {1}", firstRequested, firstAccepted);
        Vector3d accepted = new(
            Fixed64.FromFraction(11, 8),
            Fixed64.Zero,
            Fixed64.Zero);
        actor.Body.Position3d.Should().Be(accepted);
        actor.Navigator.Position.Should().Be(accepted);
        actor.Navigator.Rotation.Should().Be(actor.Body.Rotation);
        actor.Navigator.Velocity.Should().Be(
            (actor.Navigator.Position - actor.Navigator.LastPosition) * fixture.Trailblazer.InvDeltaTime);
        actor.Navigator.LastCommittedCell.Should().NotBeNull();
        actor.Navigator.LastCommittedCell!.Value.Address.Should().Be(
            new NavigationCellAddress("gravitas-wall", new VoxelIndex(5, 4, 4)));
        GravitasOccupancyAssertions.AssertHandoff(fixture.Trailblazer.World, actor.Navigator,
            new VoxelIndex(4, 4, 4), new VoxelIndex(5, 4, 4), crossScanCells);
        actor.Navigator.Motor!.IsInGas.Should().BeTrue();
        actor.Navigator.Motor.TraversalInProgress.Should().BeFalse();
    }
}
