using System;
using FixedMathSharp;
using FluentAssertions;
using Gravitas;
using Gravitas.Queries;
using Gravitas.Support;
using GridForge.Spatial;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed class GravitasNavigator3DLifecycleTests
{
    [Fact]
    public void ResetClockAtThePreparedFrame_ShouldRejectBeforeChangingAcceptedPose()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        using GravitasNavigatorActor actor = fixture.CreateActor();
        actor.Navigator.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast);
        fixture.Prepare(actor);
        fixture.Gravitas.LateSimulate();
        Vector3d before = actor.Navigator.Position;
        actor.Body.Position3d.Should().NotBe(before);
        long prepared = fixture.Trailblazer.FrameCount;
        fixture.Trailblazer.Reset();
        for (int i = 0; i < prepared; i++) fixture.Trailblazer.Simulate();

        Action commit = actor.Navigator.LateSimulate;
        commit.Should().Throw<InvalidOperationException>();
        actor.Navigator.Position.Should().Be(before);
        actor.Navigator.Velocity.Should().Be(Vector3d.Zero);
        actor.Navigator.Motor!.TraversalInProgress.Should().BeTrue();
        actor.Navigator.AbortFrameMotion();
        actor.Navigator.Motor.TraversalInProgress.Should().BeFalse();
        commit.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ClockResetDuringSteeringCannotSubmitATurnFromTheInterruptedFrame()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        using var actor = fixture.CreateActor(rotation: FixedQuaternion.Identity);
        var navigator = actor.Navigator;
        navigator.Steering!.CanPathfind = false;
        navigator.Steering.Events.OnInvalidPath += fixture.Trailblazer.Reset;
        navigator.Turning!.RequestTurnDirection(navigator.Forward, Vector3d.Right, Fixed64.One);
        navigator.ApplyGuidedTrekRequest(fixture.CreateQuery());

        Assert.Throws<InvalidOperationException>(() => fixture.Prepare(actor));
        Assert.Equal(FixedQuaternion.Identity, actor.Body.RotationTransform.WorldRotation);
        Assert.True(navigator.Turning.HasPendingTurn);
        Assert.False(navigator.Motor!.TraversalInProgress);
    }

    [Fact]
    public void ClockResetDuringCollisionDecisionCannotSubmitAStaleBodyPose()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        using var actor = fixture.CreateActor();
        var navigator = actor.Navigator;
        navigator.FaceMovement = false;
        navigator.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast);
        fixture.Step(actor);
        Assert.NotEqual(navigator.LastPosition, navigator.Position);

        var committed = actor.Body.PositionTransform.WorldPosition;
        navigator.NotifyCollision();
        navigator.Turning!.CanTurnOnCollision = () =>
        {
            fixture.Trailblazer.Reset();
            return true;
        };
        navigator.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast);
        Assert.Throws<InvalidOperationException>(() => fixture.Prepare(actor));
        Assert.Equal(committed, actor.Body.PositionTransform.WorldPosition);
        Assert.False(navigator.Turning.IsTurnPrepared);
        Assert.False(navigator.Motor!.TraversalInProgress);
        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
    }

    [Fact]
    public void AbortPreservesCommittedSupportAndLeavesHostRollbackToTheCaller()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        using var actor = fixture.CreateActor(rotation: FixedQuaternion.Identity);
        var navigator = actor.Navigator;
        fixture.Step(actor);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        navigator.Turning!.RetargetTurnDirection(navigator.Forward, Vector3d.Right, Fixed64.Half);
        fixture.Prepare(actor);
        var proposal = actor.Body.RotationTransform.WorldRotation;
        Assert.NotEqual(FixedQuaternion.Identity, proposal);

        navigator.AbortFrameMotion();
        Assert.Equal(FixedQuaternion.Identity, navigator.Rotation);
        Assert.False(navigator.Turning.TargetReached);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
        Assert.Equal(proposal, actor.Body.RotationTransform.WorldRotation);
        actor.Body.RotationTransform.LocalRotation = navigator.Rotation;
        fixture.Resolve();

        fixture.Step(actor);
        Assert.Equal(proposal, navigator.Rotation);
    }

    [Fact]
    public void EarlyCommitKeepsThePreparedFrameForOnePhysicsResolution()
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false);
        using var actor = world.CreateActor();
        actor.Navigator.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast);
        world.Prepare(actor);
        Assert.Throws<InvalidOperationException>(actor.Navigator.LateSimulate);
        Assert.Equal(world.StartRoot, actor.Navigator.Position);
        Assert.Null(actor.Navigator.LastCommittedCell);
        world.Resolve(actor);
        Assert.NotEqual(world.StartRoot, actor.Navigator.Position);
        Assert.Equal(actor.Body.Position3d, actor.Navigator.Position);
    }

    [Fact]
    public void FrameContract_ShouldRejectMissingOrDuplicatePhasesWithoutDoubleCommit()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        using GravitasNavigatorActor actor = fixture.CreateActor();
        int committedCellChanges = 0;
        actor.Navigator.CommittedCellChanged += _ => committedCellChanges++;

        Action commitWithoutPrepare = actor.Navigator.LateSimulate;
        commitWithoutPrepare.Should().Throw<InvalidOperationException>();
        committedCellChanges.Should().Be(0);

        fixture.Prepare(actor);
        Action duplicatePrepare = actor.Navigator.Simulate;
        duplicatePrepare.Should().Throw<InvalidOperationException>();
        actor.Navigator.Motor!.TraversalInProgress.Should().BeTrue();

        var handler = actor.Navigator.Motor.Handler;
        var replacement = new MoveLocomotion();
        Assert.Throws<InvalidOperationException>(() => handler.Replace(replacement));

        fixture.Resolve(actor);
        committedCellChanges.Should().Be(1);
        actor.Navigator.Motor.TraversalInProgress.Should().BeFalse();
        handler.Replace(replacement);
        Assert.Same(replacement, handler.Move);

        Action duplicateCommit = actor.Navigator.LateSimulate;
        duplicateCommit.Should().Throw<InvalidOperationException>();
        committedCellChanges.Should().Be(1);
    }

    [Fact]
    public void StalePreparedFrame_ShouldRejectFinalizationUntilResetAbortsTheMotorWork()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        using GravitasNavigatorActor actor = fixture.CreateActor();
        int committedCellChanges = 0;
        actor.Navigator.CommittedCellChanged += _ => committedCellChanges++;

        fixture.Prepare(actor);
        fixture.Gravitas.LateSimulate();
        fixture.Trailblazer.Simulate();

        Action staleCommit = actor.Navigator.LateSimulate;
        staleCommit.Should().Throw<InvalidOperationException>();
        var motor = actor.Navigator.Motor!;
        motor.TraversalInProgress.Should().BeTrue();
        committedCellChanges.Should().Be(0);

        actor.Navigator.Reset();

        actor.Navigator.IsActive.Should().BeFalse();
        actor.Navigator.Motor.Should().BeNull();
        motor.TraversalInProgress.Should().BeFalse();
        committedCellChanges.Should().Be(0);
    }

    [Fact]
    public void DiscardedPreparedFrame_ShouldBeClosedByRepeatedResetWithoutPublishingACommit()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        using GravitasNavigatorActor actor = fixture.CreateActor();
        int committedCellChanges = 0;
        actor.Navigator.CommittedCellChanged += _ => committedCellChanges++;
        actor.Navigator.ApplyGuidedTrekRequest(fixture.CreateQuery(), TrekSpeed.Fast);

        fixture.Prepare(actor);
        var motor = actor.Navigator.Motor!;
        motor.TraversalInProgress.Should().BeTrue();

        actor.Navigator.Reset();
        actor.Navigator.Reset();

        actor.Navigator.IsActive.Should().BeFalse();
        actor.Navigator.Motor.Should().BeNull();
        motor.TraversalInProgress.Should().BeFalse();
        actor.Navigator.LastCommittedCell.Should().BeNull();
        committedCellChanges.Should().Be(0);
    }

    [Fact]
    public void ResetAfterCommit_ShouldNotReuseThePreviousGuideOrGroundContact()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(
            addWall: false,
            addSupport: true);
        using GravitasNavigatorActor actor = fixture.CreateActor(
            carrierIdResolver: _ => 5);
        actor.Navigator.ApplyGuidedTrekRequest(fixture.CreateQuery(), TrekSpeed.Fast);
        fixture.Step(actor);
        actor.Navigator.Motor!.IsOnSolid.Should().BeTrue();

        actor.Navigator.Reset();
        fixture.DeactivateSupport();
        fixture.Reactivate(actor, new TrekCondition
        {
            Medium = TraversalMedium.Gas,
            SurfaceLevel = fixture.StartFoot.Y
        });

        fixture.Step(actor);

        actor.Navigator.Position.Should().Be(fixture.StartRoot);
        actor.Body.Position3d.Should().Be(fixture.StartRoot);
        actor.Navigator.IsGuided.Should().BeFalse();
        actor.Navigator.Motor!.IsInGas.Should().BeTrue();
        actor.Navigator.Motor.CurrentState.GroundState.Should().BeNull();
        actor.Navigator.Motor.Handler.Platform.ActivePlatform.Should().BeNull();
    }

    [Fact]
    public void StableActorBatch_ShouldExposeEveryAcceptedPoseAndCellAfterLateSimulation()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        using GravitasNavigatorActor first = fixture.CreateActor();
        using GravitasNavigatorActor second = fixture.CreateActor(
            fixture.EndRoot,
            FixedQuaternion.FromDirection(Vector3d.Left));
        first.Navigator.ApplyGuidedTrekRequest(fixture.CreateQuery(), TrekSpeed.Fast);
        second.Navigator.ApplyGuidedTrekRequest(
            fixture.CreateQuery(fixture.EndFoot, fixture.StartFoot),
            TrekSpeed.Fast);
        int firstCellChanges = 0;
        int secondCellChanges = 0;
        first.Navigator.CommittedCellChanged += _ => firstCellChanges++;
        second.Navigator.CommittedCellChanged += _ => secondCellChanges++;

        fixture.Step(first, second);

        first.Navigator.Position.Should().Be(first.Body.Position3d);
        second.Navigator.Position.Should().Be(second.Body.Position3d);
        first.Navigator.Position.Should().Be(
            fixture.StartRoot + Vector3d.Right * Fixed64.FromFraction(1, 64));
        second.Navigator.Position.Should().Be(
            fixture.EndRoot + Vector3d.Left * Fixed64.FromFraction(1, 64));
        first.Navigator.LastCommittedCell!.Value.Address.Should().Be(
            new NavigationCellAddress("gravitas-wall", new VoxelIndex(4, 4, 4)));
        second.Navigator.LastCommittedCell!.Value.Address.Should().Be(
            new NavigationCellAddress("gravitas-wall", new VoxelIndex(6, 4, 4)));
        firstCellChanges.Should().Be(1);
        secondCellChanges.Should().Be(1);
    }

    [Fact]
    public void Adapter_ShouldRejectAnInactiveOrNonKinematicBodyBeforePreparingMotion()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        using GravitasNavigatorActor dynamicActor = fixture.CreateActor();
        dynamicActor.Body.SetMotionType(PhysicsMobilityType.Dynamic);

        Action simulateDynamic = dynamicActor.Navigator.Simulate;
        simulateDynamic.Should().Throw<InvalidOperationException>();
        dynamicActor.Navigator.Motor!.TraversalInProgress.Should().BeFalse();

        using GravitasNavigatorActor inactiveActor = fixture.CreateActor();
        inactiveActor.Body.Deactivate();

        Action simulateInactive = inactiveActor.Navigator.Simulate;
        simulateInactive.Should().Throw<InvalidOperationException>();
        inactiveActor.Navigator.Motor!.TraversalInProgress.Should().BeFalse();
    }

    [Fact]
    public void FailedHostSubmissionCanRetryTheSameTurnAfterRepairingTheTransform()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        using GravitasNavigatorActor actor = fixture.CreateActor(rotation: FixedQuaternion.Identity);
        actor.Navigator.Turning!.RetargetTurnDirection(actor.Navigator.Forward, Vector3d.Right, Fixed64.One);
        fixture.Prepare();
        var singularParent = new FixedTransform(
            Vector3d.Zero,
            FixedQuaternion.Identity,
            new Vector3d(Fixed64.Zero, Fixed64.One, Fixed64.One));
        actor.Body.PositionTransform.SetParentKeepingLocal(singularParent);

        Action prepare = actor.Navigator.Simulate;

        prepare.Should().Throw<InvalidOperationException>();
        actor.Navigator.Motor!.TraversalInProgress.Should().BeFalse();
        actor.Navigator.Turning.TargetReached.Should().BeFalse();
        actor.Navigator.Rotation.Should().Be(FixedQuaternion.Identity);
        Assert.Throws<InvalidOperationException>(actor.Navigator.LateSimulate);

        actor.Body.PositionTransform.SetParentKeepingLocal(null);
        actor.Navigator.Simulate();
        fixture.Resolve(actor);
        actor.Navigator.Rotation.Should().Be(FixedQuaternion.FromDirection(Vector3d.Right));
        actor.Navigator.Turning.TargetReached.Should().BeTrue();
    }

    [Fact]
    public void DisabledSupportSourceCannotSubmitOrCommitEvenWhileTheBodyIsActive()
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false);
        using var actor = world.CreateActor();
        var navigator = actor.Navigator;
        navigator.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast);
        actor.Body.Collider.IsActive = false;
        Assert.True(actor.Body.Active);
        Assert.Throws<InvalidOperationException>(() => world.Prepare(actor));
        Assert.False(navigator.HasPreparedFrame);
        Assert.False(navigator.Motor!.TraversalInProgress);
        Assert.Equal(world.StartRoot, actor.Body.PositionTransform.WorldPosition);

        actor.Body.Collider.IsActive = true;
        navigator.Simulate();
        world.Gravitas.LateSimulate();
        actor.Body.Collider.IsActive = false;
        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
        Assert.Equal(world.StartRoot, navigator.Position);
        Assert.True(navigator.HasPreparedFrame);
        navigator.AbortFrameMotion();
        world.Trailblazer.LateSimulate();
    }

    [Fact]
    public void SourceDisabledBySteeringPreventsTransformSubmission()
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false);
        using var actor = world.CreateActor(rotation: FixedQuaternion.Identity);
        var navigator = actor.Navigator;
        navigator.Steering!.CanPathfind = false;
        navigator.Steering.Events.OnInvalidPath += () => actor.Body.Collider.IsActive = false;
        navigator.Turning!.RequestTurnDirection(navigator.Forward, Vector3d.Right, Fixed64.One);
        navigator.ApplyGuidedTrekRequest(world.CreateQuery());

        Assert.Throws<InvalidOperationException>(() => world.Prepare(actor));
        Assert.False(actor.Body.Collider.IsActive);
        Assert.False(navigator.HasPreparedFrame);
        Assert.False(navigator.Motor!.TraversalInProgress);
        Assert.Equal(FixedQuaternion.Identity, actor.Body.RotationTransform.WorldRotation);
        Assert.True(navigator.Turning.HasPendingTurn);
        world.Resolve();
    }

    [Fact]
    public void ConstructionContract_ShouldValidateBindingsProbeGeometryAndSafeReset()
    {
        using var first = new GravitasNavigatorScenarioFixture(addWall: false);
        using var second = new GravitasNavigatorScenarioFixture(addWall: false);
        using GravitasNavigatorActor actor = first.CreateActor();

        Action nullBody = () => new GravitasNavigator3D(
            first.Trailblazer,
            null!,
            PhysicsLayerMask.None,
            Fixed64.Quarter,
            Fixed64.FromFraction(1, 8),
            Fixed64.Quarter);
        Action crossWorld = () => new GravitasNavigator3D(
            second.Trailblazer,
            actor.Body,
            PhysicsLayerMask.None,
            Fixed64.Quarter,
            Fixed64.FromFraction(1, 8),
            Fixed64.Quarter);
        Action nullContext = () => new GravitasNavigator3D(
            null!,
            actor.Body,
            PhysicsLayerMask.None,
            Fixed64.Quarter,
            Fixed64.FromFraction(1, 8),
            Fixed64.Quarter);
        Action zeroProbeRadius = () => new GravitasNavigator3D(
            first.Trailblazer,
            actor.Body,
            PhysicsLayerMask.None,
            Fixed64.Zero,
            Fixed64.Zero,
            Fixed64.Quarter);
        Action negativeProbeOffset = () => new GravitasNavigator3D(
            first.Trailblazer,
            actor.Body,
            PhysicsLayerMask.None,
            Fixed64.Quarter,
            -Fixed64.Epsilon,
            Fixed64.Quarter);
        Action zeroProbeDistance = () => new GravitasNavigator3D(
            first.Trailblazer,
            actor.Body,
            PhysicsLayerMask.None,
            Fixed64.Quarter,
            Fixed64.Zero,
            Fixed64.Zero);

        nullBody.Should().Throw<ArgumentNullException>();
        crossWorld.Should().Throw<ArgumentException>();
        nullContext.Should().Throw<ArgumentNullException>();
        zeroProbeRadius.Should().Throw<ArgumentOutOfRangeException>();
        Assert.Throws<ArgumentOutOfRangeException>(() => new GravitasNavigator3D(first.Trailblazer,
            actor.Body, PhysicsLayerMask.None, (Fixed64)4096 + Fixed64.MinIncrement, Fixed64.Zero, Fixed64.Quarter));
        negativeProbeOffset.Should().Throw<ArgumentOutOfRangeException>();
        zeroProbeDistance.Should().Throw<ArgumentOutOfRangeException>();

        var uninitialized = new GravitasNavigator3D(
            first.Trailblazer,
            actor.Body,
            PhysicsLayerMask.FromLayer(3),
            (Fixed64)4096,
            Fixed64.FromFraction(1, 8),
            Fixed64.Quarter);
        uninitialized.Body.Should().BeSameAs(actor.Body);
        uninitialized.SupportLayers.Should().Be(PhysicsLayerMask.FromLayer(3));
        uninitialized.ConfigureSupportQueryBudget(default, new PhysicsQueryScratch(0, 0));
        uninitialized.ClearSupportQueryBudget();
        uninitialized.LastSupportQueryExecutionStatus.Should().BeNull();

        Action resetBeforeSetup = uninitialized.Reset;
        resetBeforeSetup.Should().NotThrow();
        uninitialized.IsActive.Should().BeFalse();
    }

    [Fact]
    public void ResetAdapter_ShouldRejectRebindingAwayFromTheBodyWorld()
    {
        using var first = new GravitasNavigatorScenarioFixture(addWall: false);
        using var second = new GravitasNavigatorScenarioFixture(addWall: false);
        using GravitasNavigatorActor actor = first.CreateActor();
        actor.Navigator.Reset();

        Action rebind = () => actor.Navigator.Setup(
            second.Trailblazer,
            first.StartRoot,
            first.Profile,
            FixedQuaternion.FromDirection(Vector3d.Right));

        rebind.Should().Throw<ArgumentException>();
        actor.Navigator.Context.Should().BeNull();
        actor.Navigator.IsActive.Should().BeFalse();
    }
}
