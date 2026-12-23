using System;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Grids;
using Trailblazer.Navigation.Turning;
using Xunit;

namespace Trailblazer.Tests.Navigation.Turning;

public class NavTurningTests
{
    [Fact]
    public void NegativeToleranceCannotSilentlyHoldAnAlignedActor()
    {
        var right = Vector3d.Right;
        Assert.Throws<ArgumentException>(() => NavTurning.IsAligned(right, right, -Fixed64.One));
        Assert.Throws<ArgumentException>(() => NavTurning.NeedsTurn(right, right, -Fixed64.One));
        Assert.True(NavTurning.IsAligned(right, right, Fixed64.Zero));
    }

    [Fact]
    public void ExactAlignmentRequiresADirectionAndDistinguishesSmallOffsets()
    {
        Assert.False(NavTurning.IsAligned(Vector3d.Zero, Vector3d.Zero));
        Assert.False(NavTurning.NeedsTurn(Vector3d.Zero, Vector3d.Zero));

        var diagonal = new Vector3d(3, -4, 5);
        Assert.True(NavTurning.IsAligned(diagonal, diagonal, Fixed64.Zero));
        Assert.False(NavTurning.NeedsTurn(diagonal, diagonal, Fixed64.Zero));

        var braking = Vector3d.Right * Fixed64.Quarter;
        Assert.True(NavTurning.IsAligned(Vector3d.Right, braking, Fixed64.Zero));
        var offset = braking + Vector3d.Up * Fixed64.Epsilon;
        Assert.False(NavTurning.IsAligned(Vector3d.Right, offset, Fixed64.Zero));
        Assert.True(NavTurning.NeedsTurn(Vector3d.Right, offset, Fixed64.Zero));
    }

    private static FixedQuaternion Prepare(NavTurning turn, FixedQuaternion pose) =>
        turn.Simulate(Vector3d.Zero, Vector3d.Zero, pose.Rotate(Vector3d.Forward), pose);

    [Fact]
    public void FrameAimOverridesTravelOnlyOnCommitAndTravelWaitsForBothRequests()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning(context, Fixed64.One) { Settings = TurnSettings.Immediate };
        var pose = FixedQuaternion.Identity;
        var right = FixedQuaternion.FromDirection(Vector3d.Right);
        var left = FixedQuaternion.FromDirection(Vector3d.Left);
        var rear = FixedQuaternion.FromDirection(Vector3d.Backward);

        FixedQuaternion Propose(Vector3d? facing)
        {
            context.Simulate();
            return turn.Simulate(default, default, pose.Rotate(Vector3d.Forward), pose,
                facing, travelHeading: Vector3d.Backward);
        }
        void Accept(FixedQuaternion resolved)
        {
            turn.LateSimulate(resolved);
            pose = resolved;
            context.LateSimulate();
        }

        turn.RetargetTurnDirection(Vector3d.Forward, Vector3d.Right);
        turn.RequestTurnDirection(Vector3d.Forward, Vector3d.Left);
        Assert.Equal(FixedQuaternion.FromDirection(Vector3d.Up), Propose(Vector3d.Up));
        turn.AbortTurn();
        context.LateSimulate();
        Assert.Equal(right, turn.TargetRotation);
        Assert.True(turn.HasPendingTurn);

        Assert.Equal(right, Propose(null));
        Accept(pose);
        Assert.False(turn.TargetReached);
        Assert.True(turn.HasPendingTurn);
        Assert.Equal(right, Propose(null));
        Accept(-right);
        Assert.True(turn.TargetReached);
        Assert.Equal(left, Propose(null));
        Accept(left);
        Assert.Equal(rear, Propose(Vector3d.Zero));
        Accept(rear);

        turn.RequestTurnDirection(Vector3d.Backward, Vector3d.Right);
        Assert.Equal(left, Propose(Vector3d.Left));
        Accept(pose);
        Assert.False(turn.HasPendingTurn);
        Assert.False(turn.TargetReached);
        Assert.Equal(left, turn.TargetRotation);
    }

    [Fact]
    public void FullAcceptanceMatchesTheShortcutAcrossActiveBufferedAndIdleFrames()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var split = new NavTurning(context, Fixed64.One);
        var direct = new NavTurning(context, Fixed64.One);
        var pose = FixedQuaternion.Identity;
        foreach (var turn in new[] { split, direct })
        {
            turn.RetargetTurnDirection(Vector3d.Forward, Vector3d.Right, Fixed64.Half);
            turn.RequestTurnDirection(Vector3d.Forward, Vector3d.Left, Fixed64.One);
        }

        for (int frame = 0; frame < 40; frame++)
        {
            context.Simulate();
            var proposed = Prepare(split, pose);
            Assert.Equal(direct.TargetReached, split.TargetReached);
            Assert.Equal(direct.HasPendingTurn, split.HasPendingTurn);
            Assert.Equal(direct.TargetRotation, split.TargetRotation);
            bool moved = direct.TrySimulateTurn(default, default, pose.Rotate(Vector3d.Forward), pose, out var applied);
            Assert.Equal(proposed, applied);
            if (!moved)
                Assert.Equal(pose, applied);
            split.LateSimulate(proposed);
            pose = proposed;
            context.LateSimulate();
        }
        Assert.Equal(FixedQuaternion.FromDirection(Vector3d.Left), pose);
        Assert.True(split.TargetReached);
        Assert.False(split.HasPendingTurn);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void AClippedTurnResumesFromTheAcceptedPoseAndRestoresItsOwnFraction(bool memoryPack)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning(context, Fixed64.One);
        var right = FixedQuaternion.FromDirection(Vector3d.Right);
        turn.RequestTurnDirection(Vector3d.Forward, Vector3d.Right, Fixed64.Half);
        var first = Prepare(turn, FixedQuaternion.Identity);
        var clipped = FixedQuaternion.Slerp(FixedQuaternion.Identity, first, Fixed64.Half);
        turn.LateSimulate(clipped);
        turn.RequestTurnDirection(clipped.Rotate(Vector3d.Forward), Vector3d.Left, Fixed64.One);

        var saved = SerializationUtility.SerializeRecord(turn, memoryPack);
        var replay = new NavTurning(context, Fixed64.One);
        SerializationUtility.PopulateRecord(replay, saved, memoryPack);
        foreach (var controller in new[] { turn, replay })
        {
            var proposal = Prepare(controller, clipped);
            Assert.Equal(FixedQuaternion.Slerp(clipped, right, Fixed64.Half), proposal);
            Assert.False(controller.TargetReached);
            Assert.True(controller.HasPendingTurn);
            // A deflection can also reach the target earlier than proposed.
            controller.LateSimulate(right);
            Assert.True(controller.TargetReached);
            Assert.True(controller.HasPendingTurn);
            Assert.Equal(FixedQuaternion.FromDirection(Vector3d.Left), Step(controller, right));
        }
    }

    [Fact]
    public void OnlyOneProposalCanSpendABufferedTurn()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning(context, Fixed64.One);
        var pose = FixedQuaternion.Identity;
        turn.RequestTurnDirection(Vector3d.Forward, Vector3d.Right, Fixed64.One);
        Assert.Throws<ArgumentException>(() => turn.Simulate(default, default, Vector3d.Forward, FixedQuaternion.Zero));
        var proposal = Prepare(turn, pose);
        Assert.Throws<InvalidOperationException>(() => Prepare(turn, pose));
        Assert.Throws<InvalidOperationException>(turn.CancelTurn);
        Assert.Throws<InvalidOperationException>(() => turn.BindContext(context));
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.SerializeRecord(turn, false));
        Assert.Throws<ArgumentException>(() => turn.LateSimulate(FixedQuaternion.Zero));
        Assert.True(turn.IsTurnPrepared);
        Assert.True(turn.HasPendingTurn);
        Assert.True(turn.TargetReached);
        turn.AbortTurn();
        Assert.False(turn.IsTurnPrepared);
        Assert.True(turn.HasPendingTurn);
        Assert.Equal(proposal, Prepare(turn, pose));
        turn.LateSimulate(pose);
        Assert.False(turn.HasPendingTurn);
        Assert.False(turn.TargetReached);
        Assert.Throws<InvalidOperationException>(() => turn.LateSimulate(proposal));
        Assert.Equal(proposal, Step(turn, pose));
    }

    [Fact]
    public void StaleProposalsCanOnlyBeDiscarded()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning(context, Fixed64.One);
        turn.RequestTurnDirection(Vector3d.Forward, Vector3d.Right, Fixed64.One);
        var pose = FixedQuaternion.Identity;
        var proposal = Prepare(turn, pose);
        context.World.Reset();
        Assert.Throws<InvalidOperationException>(() => turn.LateSimulate(proposal));
        turn.AbortTurn();
        Assert.True(turn.HasPendingTurn);
        Assert.Equal(proposal, Prepare(turn, pose));
        context.Reset();
        Assert.Throws<InvalidOperationException>(() => turn.LateSimulate(proposal));
        turn.AbortTurn();
        Assert.Equal(proposal, Prepare(turn, pose));
        context.Simulate();
        Assert.Throws<InvalidOperationException>(() => turn.LateSimulate(proposal));
        turn.AbortTurn();
        Assert.Equal(proposal, Prepare(turn, pose));
        context.Dispose();
        Assert.Throws<ObjectDisposedException>(() => turn.LateSimulate(proposal));
        turn.AbortTurn();
        Assert.True(turn.HasPendingTurn);
    }

    [Fact]
    public void CollisionEvidenceSurvivesAbortAndCannotBeConsumedByAReentrantOrStaleStep()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning(context, Fixed64.One);
        turn.NotifyCollision();
        var pose = FixedQuaternion.Identity;
        turn.CanTurnOnCollision = () =>
        {
            Assert.Throws<InvalidOperationException>(() => Prepare(turn, pose));
            Assert.Throws<InvalidOperationException>(turn.AbortTurn);
            context.Reset();
            return true;
        };
        Assert.Throws<InvalidOperationException>(() =>
            turn.TrySimulateTurn(Vector3d.Right, default, Vector3d.Forward, pose, out _));
        Assert.False(turn.IsTurnPrepared);
        turn.CanTurnOnCollision = null;
        turn.Simulate(Vector3d.Right, default, Vector3d.Forward, pose);
        turn.AbortTurn();
        Assert.False(turn.HasPendingTurn);
        turn.Simulate(Vector3d.Right, default, Vector3d.Forward, pose);
        turn.LateSimulate(pose);
        Assert.True(turn.HasPendingTurn);
        turn.CancelTurn();
        turn.NotifyCollision();
        turn.Simulate(Vector3d.Forward, default, Vector3d.Forward, pose);
        turn.LateSimulate(pose);
        Assert.False(turn.HasPendingTurn);
    }

    [Fact]
    public void BufferingImmediateSuccessor_ShouldNotAccelerateActiveTurn()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var control = new NavTurning(context, Fixed64.One);
        var queued = new NavTurning(context, Fixed64.One);
        foreach (var turn in new[] { control, queued })
            turn.RequestTurnDirection(Vector3d.Forward, Vector3d.Right, Fixed64.Half);

        var first = Step(control, FixedQuaternion.Identity);
        Step(queued, FixedQuaternion.Identity).Should().Be(first);
        queued.RequestTurnDirection(first.Rotate(Vector3d.Forward), Vector3d.Left, Fixed64.One);

        Step(queued, first).Should().Be(Step(control, first));
        queued.TargetReached.Should().BeFalse();
    }

    private static FixedQuaternion Step(NavTurning turn, FixedQuaternion rotation)
    {
        turn.TrySimulateTurn(Vector3d.Zero, Vector3d.Zero, rotation.Rotate(Vector3d.Forward),
            rotation, out var next).Should().BeTrue();
        return next;
    }

    [Fact]
    public void AlignmentUsesAcceptedDirectionsEvenBeforeTheFirstStep()
    {
        var turn = new NavTurning(TestWorld.Context, Fixed64.One);
        turn.RequestTurnDirection(Vector3d.Right, Vector3d.Backward, Fixed64.One);

        // The canonical yaw and pitch quaternions differ by 120 degrees. The two directions are perpendicular.
        NavTurning.IsAligned(Vector3d.Right * 3, Vector3d.Up * 4, (Fixed64)91).Should().BeTrue();
        NavTurning.IsAligned(Vector3d.Right, Vector3d.Up, (Fixed64)89).Should().BeFalse();
        NavTurning.NeedsTurn(Vector3d.Right, Vector3d.Up, (Fixed64)91).Should().BeFalse();
        NavTurning.NeedsTurn(Vector3d.Right * Fixed64.Epsilon, Vector3d.Up * Fixed64.Epsilon).Should().BeTrue();
        NavTurning.IsAligned(Vector3d.Right, Vector3d.Right).Should().BeTrue();
        var tiny = Vector3d.Forward + Vector3d.Right * Fixed64.FromFraction(1, 100000);
        NavTurning.IsAligned(Vector3d.Forward, tiny, Fixed64.Zero).Should().BeFalse();
        NavTurning.IsAligned(Vector3d.Forward, tiny).Should().BeTrue();
        NavTurning.IsAligned(Vector3d.Right, Vector3d.Backward).Should().BeFalse();
        Assert.True(NavTurning.IsAligned(Vector3d.Right, Vector3d.Left, (Fixed64)181));
        Assert.False(NavTurning.IsAligned(Vector3d.Right, Vector3d.Left, (Fixed64)170));
        turn.TargetReached.Should().BeTrue();
        turn.HasPendingTurn.Should().BeTrue();
        Step(turn, FixedQuaternion.FromDirection(Vector3d.Right)).Should().Be(FixedQuaternion.FromDirection(Vector3d.Backward));
    }

    [Fact]
    public void StopPreservesOnlyTheLatestSuccessorUntilAnEnabledStep()
    {
        var turn = new NavTurning(TestWorld.Context, Fixed64.One);
        turn.RequestTurnDirection(Vector3d.Forward, Vector3d.Right, Fixed64.Half);
        var first = Step(turn, FixedQuaternion.Identity);
        var forward = first.Rotate(Vector3d.Forward);
        turn.RequestTurnDirection(forward, Vector3d.Left, Fixed64.Half);
        turn.RequestTurnDirection(forward, Vector3d.Backward, (Fixed64)2);
        turn.RequestTurnDirection(forward, Vector3d.Backward, (Fixed64)2);
        turn.CanTurn = false;
        turn.StopTurn();
        turn.TargetReached.Should().BeTrue();
        turn.TrySimulateTurn(default, default, forward, first, out _).Should().BeFalse();
        turn.HasPendingTurn.Should().BeTrue();
        turn.CanTurn = true;
        Step(turn, first).Should().Be(FixedQuaternion.FromDirection(Vector3d.Backward));
        turn.HasPendingTurn.Should().BeFalse();
        turn.TargetReached.Should().BeTrue();
    }

    [Fact]
    public void RetargetTracksTheLatestHeadingAndStopsWhenItReturnsWithinTolerance()
    {
        var turn = new NavTurning(TestWorld.Context, Fixed64.One);
        turn.RequestTurnDirection(Vector3d.Forward, Vector3d.Right, Fixed64.Half);
        var rotation = Step(turn, FixedQuaternion.Identity);
        var forward = rotation.Rotate(Vector3d.Forward);
        turn.RequestTurnDirection(forward, Vector3d.Backward, Fixed64.One);
        turn.RetargetTurnDirection(forward, Vector3d.Left, Fixed64.Quarter);
        turn.HasPendingTurn.Should().BeFalse();
        var left = FixedQuaternion.FromDirection(Vector3d.Left);
        turn.TargetRotation.Should().Be(left);
        turn.TargetReached.Should().BeFalse();
        var expected = FixedQuaternion.Slerp(rotation, left, Fixed64.Quarter);
        rotation = Step(turn, rotation);
        rotation.Should().Be(expected);

        forward = rotation.Rotate(Vector3d.Forward);
        turn.RequestTurnDirection(forward, Vector3d.Backward);
        turn.RetargetTurnDirection(forward, forward + Vector3d.Up * Fixed64.FromFraction(1, 100000));
        turn.TargetReached.Should().BeTrue();
        turn.HasPendingTurn.Should().BeFalse();
        turn.TrySimulateTurn(default, default, forward, rotation, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingDirectionIsNeitherAlignedNorAReplacement(bool missingForward)
    {
        var turn = new NavTurning(TestWorld.Context, Fixed64.One);
        turn.RequestTurnDirection(Vector3d.Forward, Vector3d.Right, Fixed64.Half);
        var first = Step(turn, FixedQuaternion.Identity);
        turn.RequestTurnDirection(Vector3d.Right, Vector3d.Left, Fixed64.One);
        var current = missingForward ? Vector3d.Zero : Vector3d.Backward;
        var goal = missingForward ? Vector3d.Backward : Vector3d.Zero;
        NavTurning.IsAligned(current, goal).Should().BeFalse();
        NavTurning.NeedsTurn(current, goal).Should().BeFalse();
        turn.RequestTurnDirection(current, goal);
        turn.RetargetTurnDirection(current, goal);
        Step(turn, first).Should().Be(FixedQuaternion.Slerp(first, FixedQuaternion.FromDirection(Vector3d.Right), Fixed64.Half));
        turn.StopTurn();
        Step(turn, first).Should().Be(FixedQuaternion.FromDirection(Vector3d.Left));
    }

    [Fact]
    public void CancelClearsPausedWorkAndDeferredCollision()
    {
        var turn = new NavTurning(TestWorld.Context, Fixed64.One);
        turn.RetargetTurnDirection(Vector3d.Forward, Vector3d.Right);
        turn.RequestTurnDirection(Vector3d.Forward, Vector3d.Left);
        turn.NotifyCollision();
        turn.CanTurn = false;
        turn.CancelTurn();
        turn.CanTurn.Should().BeFalse();
        turn.CanTurn = true;
        turn.TargetReached.Should().BeTrue();
        turn.TrySimulateTurn(Vector3d.Right, default, Vector3d.Forward, FixedQuaternion.Identity, out _).Should().BeFalse();
        turn.HasPendingTurn.Should().BeFalse();
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("pause")]
    [InlineData("request")]
    public void CollisionPredicateMayChangeThePendingWork(string action)
    {
        var turn = new NavTurning(TestWorld.Context, Fixed64.One);
        turn.NotifyCollision();
        turn.CanTurnOnCollision = () =>
        {
            if (action == "cancel")
                turn.CancelTurn();
            else if (action == "pause")
                turn.CanTurn = false;
            else
                turn.RequestTurnDirection(Vector3d.Forward, Vector3d.Left, Fixed64.One);
            return true;
        };
        turn.TrySimulateTurn(Vector3d.Right, default, Vector3d.Forward, FixedQuaternion.Identity, out _).Should().BeFalse();
        turn.HasPendingTurn.Should().Be(action == "request");
        if (action == "request")
            Step(turn, FixedQuaternion.Identity).Should().Be(FixedQuaternion.FromDirection(Vector3d.Left));
    }

    [Fact]
    public void Construction_ShouldRejectUnusableContexts()
    {
        Action missing = () => _ = new NavTurning(null!, Fixed64.One);

        TrailblazerWorldContext disposedContext = TrailblazerWorldContext.CreateOwned();
        disposedContext.Dispose();
        Action disposed = () => _ = new NavTurning(disposedContext, Fixed64.One);

        var inactiveWorld = new GridWorld();
        using TrailblazerWorldContext inactiveContext = TrailblazerWorldContext.Attach(inactiveWorld);
        inactiveWorld.Dispose();
        Action inactive = () => _ = new NavTurning(inactiveContext, Fixed64.One);

        missing.Should().Throw<ArgumentNullException>();
        disposed.Should().Throw<ObjectDisposedException>();
        inactive.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void SimulateTurn_Should_BufferAutoTurn_After_Collision_And_Movement()
    {
        NavTurning turn = new(TestWorld.Context, Fixed64.One);
        turn.OnInitialize(radius: (Fixed64)1);
        MockTurnAgent mockNav = new()
        {
            Position = new Vector3d(2, 0, 0),
            LastPosition = Vector3d.Zero,
            Forward = Vector3d.Forward,
            Rotation = FixedQuaternion.Identity
        };

        turn.CanTurnOnCollision = () => true;

        // signal collision
        turn.NotifyCollision();

        // first call: buffers but does not apply (TargetReached still true)
        turn.TrySimulateTurn(mockNav.Position, mockNav.LastPosition, mockNav.Forward, mockNav.Rotation, out _);
        turn.TargetReached.Should().BeTrue();

        // call again: now consumes buffer, TargetReached → false
        turn.TrySimulateTurn(mockNav.Position, mockNav.LastPosition, mockNav.Forward, mockNav.Rotation, out _);
        turn.TargetReached.Should().BeFalse();
    }

    [Fact]
    public void NeedsTurn_ShouldReturnFalse_When_DirectionsAreIdentical()
    {
        var fwd = Vector3d.Right;

        // identical forward ⇒ angle = 0 ≤ min threshold
        NavTurning.NeedsTurn(fwd, fwd).Should().BeFalse();
    }

    [Fact]
    public void NeedsTurn_ShouldReturnTrue_When_AngleIsLarge()
    {
        // 90° turn definitely > min threshold
        NavTurning.NeedsTurn(Vector3d.Forward, Vector3d.Right).Should().BeTrue();
    }

    [Fact]
    public void NeedsTurn_ShouldCompareAgainstFullHeadingAngle()
    {
        Fixed64 physicalAngle = (Fixed64)8;
        Vector3d targetDirection = FixedQuaternion.AngleAxis(physicalAngle, Vector3d.Up)
            .Rotate(Vector3d.Forward);

        NavTurning.NeedsTurn(
                Vector3d.Forward,
                targetDirection,
                minAngle: (Fixed64)5)
            .Should().BeTrue("the facing changes by eight degrees");
    }

    [Fact]
    public void SimulateTurn_ShouldBufferCollisionTurn_AfterMovingPastThreshold()
    {
        // Arrange
        var turning = new NavTurning(TestWorld.Context, Fixed64.One);
        var nav = new MockTurnAgent
        {
            // We’re initially facing +X
            Forward = Vector3d.Right,
            Rotation = FixedQuaternion.Identity,
            LastPosition = Vector3d.Zero,
            // Move along +Y so the collision‐turn delta = (0,1,0) != forward
            Position = Vector3d.FromDouble(0, 0.1, 0)
        };

        // Act — signal a collision
        turning.NotifyCollision();

        // First simulate: buffers the turn but does NOT consume it
        turning.TrySimulateTurn(nav.Position, nav.LastPosition, nav.Forward, nav.Rotation, out _);
        turning.TargetReached
            .Should().BeTrue("we buffered a turn but haven't applied it yet");

        // Second simulate: consumes the buffer and kicks off the turn
        turning.TrySimulateTurn(nav.Position, nav.LastPosition, nav.Forward, nav.Rotation, out _);
        turning.TargetReached
            .Should().BeFalse("after consuming the buffer, we should be mid‐turn");
    }

    [Fact]
    public void SimulateTurn_ShouldNotBuffer_When_CanTurnOnCollisionVetoes()
    {
        var turning = new NavTurning(TestWorld.Context, Fixed64.One);
        turning.CanTurnOnCollision = () => false;

        var nav = new MockTurnAgent
        {
            LastPosition = Vector3d.Zero,
            Position = Vector3d.FromDouble(0.1, 0, 0),
            Forward = Vector3d.Right
        };

        turning.NotifyCollision();

        // Try twice—never buffers because veto is in place
        turning.TrySimulateTurn(nav.Position, nav.LastPosition, nav.Forward, nav.Rotation, out _);
        turning.TargetReached.Should().BeTrue();

        turning.TrySimulateTurn(nav.Position, nav.LastPosition, nav.Forward, nav.Rotation, out _);
        turning.TargetReached.Should().BeTrue();
    }

    [Fact]
    public void SimulateTurn_ShouldKeepCollisionArmedUntilMovementPassesThreshold()
    {
        var turning = new NavTurning(TestWorld.Context, Fixed64.One);
        turning.OnInitialize(Fixed64.One);
        turning.NotifyCollision();
        Vector3d belowThreshold = Vector3d.Right * Fixed64.FromFraction(1, 240);

        turning.TrySimulateTurn(
                belowThreshold,
                Vector3d.Zero,
                Vector3d.Forward,
                FixedQuaternion.Identity,
                out _)
            .Should().BeFalse();
        turning.TargetReached.Should().BeTrue();

        Vector3d beyondThreshold = Vector3d.Right * Fixed64.Quarter;
        turning.TrySimulateTurn(
                beyondThreshold,
                Vector3d.Zero,
                Vector3d.Forward,
                FixedQuaternion.Identity,
                out _)
            .Should().BeFalse();
        turning.TrySimulateTurn(
                beyondThreshold,
                Vector3d.Zero,
                Vector3d.Forward,
                FixedQuaternion.Identity,
                out _)
            .Should().BeTrue();
        turning.TargetReached.Should().BeFalse();
    }

    [Fact]
    public void SimulateTurn_ShouldCompleteTurn_When_TargetRotationEqualsCurrentRotation()
    {
        var turning = new NavTurning(TestWorld.Context, Fixed64.One);
        var nav = new MockTurnAgent
        {
            Rotation = FixedQuaternion.Identity,
            LastPosition = Vector3d.Zero,
            Position = Vector3d.Zero,
            Forward = Vector3d.Right
        };

        // Request a “turn” to the exact same direction → immediate arrival
        turning.RequestTurnDirection(nav.Forward, nav.Forward);
        turning.TrySimulateTurn(nav.Position, nav.LastPosition, nav.Forward, nav.Rotation, out _);

        turning.TargetReached.Should().BeTrue("we were already facing the target, so we snap immediately");
        nav.Rotation.Should().Be(FixedQuaternion.Identity);
    }

    [Fact]
    public void StopTurn_ShouldSet_TargetReached_True()
    {
        var turning = new NavTurning(TestWorld.Context, Fixed64.One);

        // force into mid-turn
        turning.RequestTurnDirection(Vector3d.Right, Vector3d.Forward);
        // StopTurn is a public API
        turning.StopTurn();

        turning.TargetReached.Should().BeTrue();
    }


    [Fact]
    public void SimulateTurn_DoesNothing_When_CanTurnIsFalse()
    {
        var turning = new NavTurning(TestWorld.Context, Fixed64.One);
        var nav = new MockTurnAgent
        {
            Position = Vector3d.Zero,
            LastPosition = Vector3d.Zero,
            Forward = Vector3d.Right,
            Rotation = FixedQuaternion.Identity
        };
        turning.CanTurn = false;

        turning.RequestTurnDirection(Vector3d.Right, Vector3d.Forward);
        turning.TrySimulateTurn(nav.Position, nav.LastPosition, nav.Forward, nav.Rotation, out _);

        // Should never leave the arrived state nor change rotation
        turning.TargetReached.Should().BeTrue();
        nav.Rotation.Should().Be(FixedQuaternion.Identity);
    }

    [Fact]
    public void RequestTurnDirection_Ignores_SmallAngles()
    {
        var turning = new NavTurning(TestWorld.Context, Fixed64.One);
        var nav = new MockTurnAgent()
        {
            Forward = Vector3d.Right
        };
        // forward and target differ by less than _minTurnRequiredAngle
        var tinyOffset = Vector3d.FromDouble(1, 0.00001, 0).Normalized;

        turning.RequestTurnDirection(nav.Forward, tinyOffset);
        turning.TargetReached.Should().BeTrue("no turn requested for angles below threshold");

        // And SimulateTurn should immediately return (no buffering)
        turning.TrySimulateTurn(nav.Position, nav.LastPosition, nav.Forward, nav.Rotation, out _);
        turning.TargetReached.Should().BeTrue();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public void SimulateTurn_WithMaxInterpolation_ReturnsCanonicalForwardRotation(int targetScale)
    {
        var turning = new NavTurning(TestWorld.Context, Fixed64.One);
        // A half-turn faces -Z. Positive scaled +Z targets resolve to identity.
        var rotation = new FixedQuaternion(Fixed64.Zero, Fixed64.One, Fixed64.Zero, Fixed64.Zero);
        var target = new Vector3d(0, 0, targetScale);

        turning.RequestTurnDirection(Vector3d.Backward, target, interpolation: Fixed64.One);

        turning.TrySimulateTurn(
                Vector3d.Zero, Vector3d.Zero, Vector3d.Backward, rotation, out FixedQuaternion applied)
            .Should().BeTrue();
        applied.Should().Be(FixedQuaternion.Identity);
        turning.TargetRotation.Should().Be(FixedQuaternion.Identity);
        turning.TargetReached.Should().BeTrue();
    }

    [Fact]
    public void RequestTurnDirection_RejectedRequestPreservesBufferedTargetAndInterpolation()
    {
        var turning = new NavTurning(TestWorld.Context, Fixed64.One);
        var rotation = new FixedQuaternion(Fixed64.Zero, Fixed64.One, Fixed64.Zero, Fixed64.Zero);

        turning.RequestTurnDirection(Vector3d.Backward, Vector3d.Forward, interpolation: Fixed64.One);
        turning.RequestTurnDirection(Vector3d.Backward, Vector3d.Backward, interpolation: Fixed64.Half);

        turning.TrySimulateTurn(
                Vector3d.Zero, Vector3d.Zero, Vector3d.Backward, rotation, out FixedQuaternion applied)
            .Should().BeTrue();
        applied.Should().Be(FixedQuaternion.Identity,
            "the rejected request must preserve both the pending target and its full interpolation");
        turning.TargetReached.Should().BeTrue();
    }

    [Fact]
    public void SimulateTurn_AfterArrival_RemainsIdle()
    {
        var turning = new NavTurning(TestWorld.Context, Fixed64.One);
        var nav = new MockTurnAgent
        {
            Position = Vector3d.Zero,
            LastPosition = Vector3d.Zero,
            Forward = Vector3d.Right,
            Rotation = FixedQuaternion.Identity
        };

        // Force into arrived state
        turning.RequestTurnDirection(nav.Forward, nav.Forward);
        turning.TrySimulateTurn(nav.Position, nav.LastPosition, nav.Forward, nav.Rotation, out _);
        turning.TargetReached.Should().BeTrue();

        // Multiple subsequent calls should leave rotation unchanged
        nav.Rotation = FixedQuaternion.FromDirection(Vector3d.Forward);
        for (int i = 0; i < 3; i++)
            turning.TrySimulateTurn(nav.Position, nav.LastPosition, nav.Forward, nav.Rotation, out _);

        nav.Rotation.Should().Be(FixedQuaternion.FromDirection(Vector3d.Forward));
    }

    [Fact]
    public void MultipleCollisions_OnlyFirst_IsBuffered()
    {
        var turning = new NavTurning(TestWorld.Context, Fixed64.One);
        var nav = new MockTurnAgent
        {
            LastPosition = Vector3d.Zero,
            Position = Vector3d.FromDouble(0, 0.2, 0),
            Forward = Vector3d.Right,
            Rotation = FixedQuaternion.Identity
        };
        turning.CanTurnOnCollision = () => true;

        // Signal two collisions before buffer is consumed
        turning.NotifyCollision();
        turning.NotifyCollision();

        // First simulate: buffer only one turn
        turning.TrySimulateTurn(nav.Position, nav.LastPosition, nav.Forward, nav.Rotation, out _);
        turning.TargetReached.Should().BeTrue();

        // Consume buffer
        turning.TrySimulateTurn(nav.Position, nav.LastPosition, nav.Forward, nav.Rotation, out _);
        turning.TargetReached.Should().BeFalse();

        // No further buffers queued:
        turning.TrySimulateTurn(nav.Position, nav.LastPosition, nav.Forward, nav.Rotation, out _);
        turning.TargetReached.Should().BeFalse();
    }
}
