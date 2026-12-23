using System;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed class GravitasNavigator3DLadderAcceptanceTests
{
    private readonly ITestOutputHelper _output;

    public GravitasNavigator3DLadderAcceptanceTests(ITestOutputHelper output) => _output = output;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AuthoredStepsSubmitOnlyTheHeldActionAndWaitForThePhysicsBatch(bool obstructed)
    {
        using var fixture = new GravitasLadderScenarioFixture(obstructClimb: obstructed);
        using var actor = fixture.CreateActor();
        var navigator = actor.Navigator;
        navigator.Motor!.Handler.Climb!.ClimbResolver = fixture;
        navigator.ApplyGuidedTrekRequest(fixture.Query(PathAlgorithm.AStar), TrekSpeed.Fast);
        // This host supplies each ladder step through the adapter instead of editing the body transform.
        for (int i = 0; i < 512 && !navigator.PendingTransition.HasValue; i++)
        {
            fixture.Trailblazer.Simulate();
            fixture.Gravitas.Simulate();
            navigator.Simulate();
            fixture.Resolve(actor);
        }
        var action = navigator.PendingTransition!.Value;
        Assert.Equal(action.SourcePosition, navigator.FootPosition);
        int frames = obstructed ? 2 : GravitasLadderScenarioFixture.ActionFrameCount;
        for (int frame = 1; frame <= frames; frame++)
        {
            fixture.Trailblazer.Simulate();
            fixture.Gravitas.Simulate();
            var origin = navigator.Position;
            var target = GravitasLadderScenarioFixture.ActionTarget(frame);
            Assert.Equal(NavigationGuideStatus.Stale, navigator.Simulate(default, target));
            Assert.Equal(origin, actor.Body.PositionTransform.WorldPosition);
            Assert.False(navigator.HasPreparedFrame);
            Assert.Equal(NavigationGuideStatus.Success, navigator.Simulate(action, target));
            Assert.Equal(target, actor.Body.PositionTransform.WorldPosition);
            Assert.Equal(origin, navigator.Position);
            Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
            fixture.Resolve(actor);
            Assert.Equal(actor.Body.Position3d, navigator.Position);
            Assert.True(navigator.Motor.IsClimbing);
            Assert.Equal(action, navigator.PendingTransition);
        }

        if (obstructed)
        {
            Assert.True(navigator.Position.Y < Fixed64.Half);
            Assert.Equal(NavigationGuideStatus.InvalidEnd, navigator.CompletePendingTransition(action));
            Assert.Equal(action, navigator.PendingTransition);
            return;
        }
        Assert.Equal(action.DestinationPosition, navigator.FootPosition);
        Assert.Equal(NavigationGuideStatus.Success, navigator.CompletePendingTransition(action));
        Assert.Equal(NavigationGuideStatus.Stale, navigator.CompletePendingTransition(action));
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void Ladder_ShouldResolveTheClimbAndDismountBeforeCompletingOnce(PathAlgorithm algorithm)
    {
        _output.WriteLine($"ladder algorithm={algorithm}: navigator-request|host-request|accepted|velocity");
        using var fixture = new GravitasLadderScenarioFixture();
        using GravitasNavigatorActor actor = fixture.CreateActor();
        actor.Navigator.Motor!.Handler.Climb!.ClimbResolver = fixture;
        actor.Navigator.ApplyGuidedTrekRequest(fixture.Query(algorithm), TrekSpeed.Fast);
        int climbStarts = 0;
        actor.Navigator.Motor.Events.OnStartClimb += _ => climbStarts++;
        for (int frame = 0; frame < 512 && !actor.Navigator.PendingTransition.HasValue; frame++)
        {
            fixture.Step(actor);
            WriteFrame(actor, frame);
        }
        actor.Navigator.PendingTransition.Should().NotBeNull(
            "position {0}, requested {1}, host {2}, medium {3}, guided {4}",
            actor.Navigator.Position, actor.NavigatorRequestedPosition, actor.HostRequestedPosition,
            actor.Navigator.Motor.CurrentState.Medium, actor.Navigator.IsGuided);
        NavigationTransitionInstruction instruction = actor.Navigator.PendingTransition!.Value;
        instruction.Id.Should().Be(GravitasLadderScenarioFixture.TransitionId);
        for (int frame = fixture.ActionFrames; frame < GravitasLadderScenarioFixture.ActionFrameCount; frame++)
        {
            fixture.Step(actor);
            actor.Navigator.PendingTransition.Should().Be(instruction);
            actor.Navigator.Position.Should().Be(actor.Body.Position3d);
            WriteFrame(actor, frame);
        }

        fixture.ActionFrames.Should().Be(GravitasLadderScenarioFixture.ActionFrameCount);
        climbStarts.Should().Be(1);
        actor.Navigator.FootPosition.Should().Be(new Vector3d((Fixed64)2, Fixed64.FromFraction(3, 2), Fixed64.Zero));
        actor.Navigator.Motor.IsOnSolid.Should().BeTrue();
        actor.Navigator.Motor.IsClimbing.Should().BeTrue();
        actor.Navigator.Motor.IsGrounded.Should().BeFalse();
        actor.Navigator.CompletePendingTransition(instruction).Should().Be(NavigationGuideStatus.Success);
        actor.Navigator.CompletePendingTransition(instruction).Should().Be(NavigationGuideStatus.Stale);
        for (int frame = 0; frame < 512 && !actor.Navigator.Steering!.IsAtDestination; frame++)
            fixture.Step(actor);
        actor.Navigator.Steering!.IsAtDestination.Should().BeTrue();
        actor.Navigator.FootPosition.Y.Should().Be(Fixed64.FromFraction(3, 2));
        actor.Navigator.LastCommittedCell.Should().NotBeNull("arrival at {0}, foot {1}",
            actor.Navigator.Position, actor.Navigator.FootPosition);
        actor.Navigator.LastCommittedCell!.Value.Address.Should().Be(
            new NavigationCellAddress(GravitasLadderScenarioFixture.MapId, new VoxelIndex(5, 4, 2)));
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void MantleRequiresBothAcceptedArrivalAndSupportInTheSameStep(bool memoryPack)
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false);
        var profile = new NavigationAgentProfile(world.Profile.Shape, default, default,
            TraversalMedia.Solid | TraversalMedia.Gas, TraversalCapability.Climb);
        using var blocked = world.CreateActor(world.StartRoot, FixedQuaternion.Identity, profile: profile,
            supportProbeOffset: Fixed64.Quarter);
        using var unsupported = world.CreateActor(world.EndRoot, FixedQuaternion.Identity, profile: profile,
            supportProbeOffset: Fixed64.Quarter);
        var first = new Ledge(blocked, world.StartRoot);
        var second = new Ledge(unsupported, world.EndRoot);
        foreach (var actor in new[] { blocked, unsupported })
        {
            var climb = actor.Navigator.Motor!.Handler.Climb!;
            climb.ValidateActiveMantleWithHost = true;
            climb.Speeds = TrekSpeeds.Uniform((Fixed64)8);
            climb.MaxClimbAcceleration = (Fixed64)256;
            actor.Navigator.ApplyInputTrekRequest(isRequestingClimb: true);
        }

        // One actor has footing before the lip. The other can reach its target over empty space.
        world.AddBox(world.StartFoot - Vector3d.Up / 2, new Vector3d(1, 1, 2), layer: 0);
        var wall = world.AddBox(world.StartRoot + Vector3d.Forward * Fixed64.FromFraction(9, 8), Vector3d.One);
        world.Step(blocked, unsupported);

        RequestMantle(blocked);
        RequestMantle(unsupported);
        world.Prepare(blocked, unsupported);
        Assert.Equal((2, 1), (first.Samples, first.Approvals));
        Assert.Equal((2, 1), (second.Samples, second.Approvals));
        Assert.Equal(first.Target, blocked.NavigatorRequestedPosition);
        Assert.Equal(second.Target, unsupported.NavigatorRequestedPosition);
        Assert.Equal(0, first.Starts);
        Assert.Equal(0, second.Starts);
        world.Resolve(blocked, unsupported);
        var accepted = blocked.Body.Position3d;
        Assert.True(accepted.Z > world.StartRoot.Z && accepted.Z <= world.StartRoot.Z + Fixed64.FromFraction(1, 8));
        Assert.Equal(accepted, blocked.Navigator.Position);
        Assert.Equal(NavigationSupportStatus.Found, blocked.Navigator.SupportStatus);
        Assert.Equal(second.Target, unsupported.Navigator.Position);
        Assert.Equal(NavigationSupportStatus.NoSupport, unsupported.Navigator.SupportStatus);
        Assert.True(blocked.Navigator.Motor!.Handler.Climb!.IsMantling);
        Assert.True(unsupported.Navigator.Motor!.Handler.Climb!.IsMantling);
        Assert.Equal((1, 0), (first.Starts, first.Stops));
        Assert.Equal((1, 0), (second.Starts, second.Stops));

        // Restore both actors at the same clock. The first is short of its exit,
        // the second is at its exit without support. Neither has released its grip.
        using var replay = new GravitasNavigatorScenarioFixture(addWall: false);
        replay.Step();
        replay.Step();
        replay.AddBox(replay.StartFoot - Vector3d.Up / 2, new Vector3d(1, 1, 2), layer: 0);
        using var restored = replay.CreateActor(accepted, FixedQuaternion.Identity, profile: profile,
            supportProbeOffset: Fixed64.Quarter);
        using var overGap = replay.CreateActor(second.Target, FixedQuaternion.Identity, profile: profile,
            supportProbeOffset: Fixed64.Quarter);
        GravitasRecordSnapshot.Load(restored.Body, GravitasRecordSnapshot.Save(blocked.Body, memoryPack));
        GravitasRecordSnapshot.Load(overGap.Body, GravitasRecordSnapshot.Save(unsupported.Body, memoryPack));
        GravitasRecordSnapshot.Load(restored.Navigator, GravitasRecordSnapshot.Save(blocked.Navigator, memoryPack));
        GravitasRecordSnapshot.Load(overGap.Navigator, GravitasRecordSnapshot.Save(unsupported.Navigator, memoryPack));
        Assert.True(restored.Navigator.Motor!.Handler.Climb!.IsMantling);
        Assert.True(restored.Navigator.Motor.Handler.Climb.ValidateActiveMantleWithHost);
        Assert.Null(restored.Navigator.Motor.Handler.Climb.ClimbResolver);
        var resumed = new Ledge(restored, replay.StartRoot);
        var resumedGap = new Ledge(overGap, replay.EndRoot);
        // This named grip moved since the save. The exit stayed pinned.
        first.Anchor = resumed.Anchor = accepted;

        wall.Deactivate();
        world.AddBox(world.EndFoot - Vector3d.Up / 2, new Vector3d(1, 1, 2), layer: 0);
        replay.AddBox(replay.EndFoot - Vector3d.Up / 2, new Vector3d(1, 1, 2), layer: 0);
        RequestMantle(blocked);
        RequestMantle(unsupported);
        RequestMantle(restored);
        RequestMantle(overGap);
        world.Step(blocked, unsupported);
        replay.Step(restored, overGap);
        Assert.Equal(first.Target, blocked.Navigator.Position);
        Assert.Equal(second.Target, unsupported.Navigator.Position);
        AssertReplay(blocked, restored);
        AssertReplay(unsupported, overGap);
        foreach (var actor in new[] { blocked, unsupported, restored, overGap })
        {
            Assert.Equal(NavigationSupportStatus.Found, actor.Navigator.SupportStatus);
            Assert.False(actor.Navigator.Motor!.IsClimbing);
        }
        Assert.Equal((1, 1), (first.Starts, first.Stops));
        Assert.Equal((1, 1), (second.Starts, second.Stops));
        Assert.Equal((0, 1), (resumed.Starts, resumed.Stops));
        Assert.Equal((0, 1), (resumedGap.Starts, resumedGap.Stops));
        Assert.Equal((3, 2), (first.Samples, first.Approvals));
        Assert.Equal((3, 2), (second.Samples, second.Approvals));
        Assert.Equal((1, 1), (resumed.Samples, resumed.Approvals));
        Assert.Equal((1, 1), (resumedGap.Samples, resumedGap.Approvals));

        void AssertReplay(GravitasNavigatorActor original, GravitasNavigatorActor copy)
        {
            Assert.Equal(original.NavigatorRequestedPosition, copy.NavigatorRequestedPosition);
            Assert.Equal(original.Navigator.Position, copy.Navigator.Position);
            Assert.Equal(copy.Body.Position3d, copy.Navigator.Position);
            Assert.Equal(original.Navigator.Velocity, copy.Navigator.Velocity);
            var expected = original.Navigator.Motor!.CurrentState;
            var actual = copy.Navigator.Motor!.CurrentState;
            Assert.Equal(expected.PreviousState, actual.PreviousState);
            Assert.Equal(expected.ToTrekCondition(), actual.ToTrekCondition());
            Assert.Equal(original.Navigator.LastCommittedCell?.Address, copy.Navigator.LastCommittedCell?.Address);
            var occupied = Assert.Single(GridOccupantManager.GetOccupiedIndices(world.Trailblazer.World, original.Navigator));
            var resumedCell = Assert.Single(GridOccupantManager.GetOccupiedIndices(replay.Trailblazer.World, copy.Navigator));
            Assert.Equal(occupied.VoxelIndex, resumedCell.VoxelIndex);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AChangedExitOrReusedLedgeCancelsBeforeHostApproval(bool reuseId)
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false);
        var profile = new NavigationAgentProfile(world.Profile.Shape, default, default,
            TraversalMedia.Solid | TraversalMedia.Gas, TraversalCapability.Climb);
        using var actor = world.CreateActor(world.StartRoot, FixedQuaternion.Identity, profile: profile);
        var probe = new Ledge(actor, world.StartRoot);
        var motor = actor.Navigator.Motor!;
        motor.Handler.Climb!.ValidateActiveMantleWithHost = true;
        actor.Navigator.ApplyInputTrekRequest(isRequestingClimb: true);
        world.Step(actor);
        RequestMantle(actor);
        world.Step(actor);
        Assert.True(motor.Handler.Climb.IsMantling);
        Assert.Equal(1, probe.Approvals);
        if (reuseId)
            probe.Lifetime++;
        else
            probe.Target += Vector3d.Up * Fixed64.MinIncrement;
        int slips = 0;
        motor.Events.OnClimbSlip = () => slips++;

        RequestMantle(actor);
        world.Prepare(actor);
        Assert.Equal((3, 1), (probe.Samples, probe.Approvals));
        Assert.True(motor.IsClimbing);
        world.Resolve(actor);
        Assert.Equal(actor.Body.Position3d, actor.Navigator.Position);
        Assert.False(motor.IsClimbing);
        Assert.Equal((1, 1, 1), (probe.Starts, slips, probe.Stops));
    }

    private static void RequestMantle(GravitasNavigatorActor actor) =>
        actor.Navigator.ApplyInputTrekRequest(Vector3d.Up, TrekSpeed.Fast, Vector3d.Forward, isRequestingClimb: true);

    private sealed class Ledge : IClimbAffordanceResolver, IActiveMantleValidator
    {
        public Vector3d Anchor;
        public Vector3d Target;
        public long Lifetime = 17;
        public int Samples { get; private set; }
        public int Approvals { get; private set; }
        public int Starts { get; private set; }
        public int Stops { get; private set; }

        public Ledge(GravitasNavigatorActor actor, Vector3d origin)
        {
            Anchor = origin;
            Target = origin + Vector3d.Forward / 4;
            var motor = actor.Navigator.Motor!;
            motor.Handler.Climb!.ClimbResolver = this;
            motor.Events.OnStartMantle = () => Starts++;
            motor.Events.OnStopClimb = () => Stops++;
            motor.Events.OnClimbSlip = () => Assert.Fail("A blocked or unsupported lip still has a valid grip.");
        }

        public bool TryResolveClimbAffordance(TrekRequest request, TransitState currentState,
            out ClimbAffordanceSnapshot snapshot)
        {
            Samples++;
            // Offer the first exit only after grabbing the ledge.
            bool offer = request.Direction == Vector3d.Up;
            snapshot = new ClimbAffordanceSnapshot(ClimbAffordanceKind.Ledge, Anchor,
                Vector3d.Backward, Vector3d.Up, affordanceId: 41, allowMantle: offer,
                mantleTargetPosition: offer ? Target : null, lifetime: Lifetime);
            return request.IsRequestingClimb;
        }

        public bool TryValidateActiveMantle(TransitState currentState, ActiveMantleState activeMantle,
            out MantleValidationSnapshot snapshot)
        {
            Assert.Equal(Anchor, activeMantle.AttachmentPoint);
            Assert.Equal(Target, activeMantle.MantleTargetPosition);
            Assert.Equal(Lifetime, activeMantle.Lifetime);
            Approvals++;
            snapshot = MantleValidationSnapshot.Continue;
            return true;
        }
    }

    [Fact]
    public void BlockedActionEntry_ShouldWaitForAcceptedMotionBeforeOfferingTheAction()
    {
        using var fixture = new GravitasLadderScenarioFixture();
        using GravitasNavigatorActor actor = fixture.CreateActor();
        var blocker = fixture.AddBox(new Vector3d(Fixed64.Half, Fixed64.Zero, Fixed64.Zero),
            new Vector3d(Fixed64.FromFraction(1, 32), (Fixed64)4, (Fixed64)2));
        actor.Navigator.Motor!.Handler.Climb!.ClimbResolver = fixture;
        actor.Navigator.ApplyGuidedTrekRequest(fixture.Query(PathAlgorithm.FlowField), TrekSpeed.Fast);
        for (int frame = 0; frame < 40; frame++)
        {
            fixture.Step(actor);
            actor.Navigator.PendingTransition.Should().BeNull();
            actor.Navigator.Position.Should().Be(actor.Body.Position3d);
            actor.Navigator.FootPosition.X.Should().BeLessThan(Fixed64.Half);
        }
        fixture.ActionFrames.Should().Be(0);

        blocker.Deactivate();
        // A stopped/stuck host may choose to retry the same destination after
        // the physical obstruction is removed; it never supplies an entry pose.
        PathQuery original = fixture.Query(PathAlgorithm.FlowField);
        var retry = new PathQuery(
            new NavigationEndpoint(actor.Navigator.FootPosition, GravitasLadderScenarioFixture.MapId),
            original.End, original.Agent, original.AreaPolicy,
            new TraversalIntent(actor.Navigator.Motor.CurrentState.Medium, original.Traversal.TargetMedia),
            original.Algorithm, original.Budget, original.AllowTransitions, original.FlowField);
        actor.Navigator.ApplyGuidedTrekRequest(retry, TrekSpeed.Fast);
        for (int frame = 0; frame < 512 && !actor.Navigator.PendingTransition.HasValue; frame++)
            fixture.Step(actor);
        actor.Navigator.PendingTransition.Should().NotBeNull();
        actor.Navigator.PendingTransition!.Value.Id.Should().Be(GravitasLadderScenarioFixture.TransitionId);
        actor.Dispose();
        fixture.Gravitas.Physics.BodyCount.Should().Be(0);

        // Fill every public lease slot after disposing a pending-action owner.
        // A leaked payload lease would prevent the last acquisition.
        var leases = new NavigationFlowFieldLease?[fixture.Trailblazer.Settings.QueryLimits.MaxFlowActivePayloadLeases];
        try
        {
            for (int i = 0; i < leases.Length; i++)
                fixture.Trailblazer.Guides.RequestFlowField(fixture.Query(PathAlgorithm.FlowField), out leases[i])
                    .Should().Be(NavigationGuideStatus.Success);
        }
        finally
        {
            foreach (NavigationFlowFieldLease? lease in leases)
                lease?.Dispose();
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void BlockedLadder_ShouldNotTreatRequestedHeightAsAnAcceptedActionDestination(PathAlgorithm algorithm)
    {
        using var fixture = new GravitasLadderScenarioFixture(obstructClimb: true);
        using GravitasNavigatorActor actor = fixture.CreateActor();
        actor.Navigator.Motor!.Handler.Climb!.ClimbResolver = fixture;
        actor.Navigator.ApplyGuidedTrekRequest(fixture.Query(algorithm), TrekSpeed.Fast);
        for (int frame = 0; frame < 512 && fixture.ActionFrames < 2; frame++)
            fixture.Step(actor);
        fixture.ActionFrames.Should().Be(2);
        actor.Navigator.Position.Should().Be(actor.Body.Position3d);
        actor.Navigator.Position.Y.Should().BeLessThan(Fixed64.Half);
        actor.Navigator.PendingTransition.Should().NotBeNull();
        var action = actor.Navigator.PendingTransition!.Value;
        actor.Navigator.FootPosition.Should().NotBe(action.DestinationPosition);
        var cell = actor.Navigator.LastCommittedCell;
        actor.Navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.InvalidEnd);
        actor.Navigator.PendingTransition.Should().Be(action);
        actor.Navigator.LastCommittedCell.Should().Be(cell);
        actor.Navigator.Steering!.IsAtDestination.Should().BeFalse();
    }

    private void WriteFrame(GravitasNavigatorActor actor, int frame)
        => GravitasMotionTrace.WriteFrame(_output, frame,
            actor.NavigatorRequestedPosition, actor.HostRequestedPosition,
            actor.Navigator.Position, actor.Navigator.Velocity);
}
