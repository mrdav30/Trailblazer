using System;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation.Turning;
using Xunit;

namespace Trailblazer.Tests.Navigation.Turning;

public class NavTurningSerializationTests
{
    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldResumeBufferedTurnAndReplaceExistingTurnState(bool useMemoryPack)
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        var source = new NavTurning(context, Fixed64.One);
        source.RequestTurnDirection(Vector3d.Forward, Vector3d.Right, interpolation: Fixed64.One);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);

        var target = new NavTurning(context, Fixed64.One);
        target.RequestTurnDirection(Vector3d.Forward, Vector3d.Left, interpolation: Fixed64.Half);
        target.TrySimulateTurn(Vector3d.Zero, Vector3d.Zero, Vector3d.Forward,
            FixedQuaternion.Identity, out _).Should().BeTrue();
        target.TargetReached.Should().BeFalse();
        target.RequestTurnDirection(Vector3d.Forward, Vector3d.Backward);
        target.NotifyCollision();

        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        target.TargetReached.Should().BeTrue();
        target.HasPendingTurn.Should().BeTrue();
        target.TargetRotation.Should().Be(FixedQuaternion.Identity);
        target.TrySimulateTurn(Vector3d.Zero, Vector3d.Zero, Vector3d.Forward,
            FixedQuaternion.Identity, out FixedQuaternion applied).Should().BeTrue();
        applied.Should().Be(FixedQuaternion.FromDirection(Vector3d.Right));
        target.TargetReached.Should().BeTrue("the buffered interpolation of one must also be restored");
        for (int frame = 0; frame < 2; frame++)
        {
            target.TrySimulateTurn(Vector3d.Left, Vector3d.Zero, Vector3d.Right,
                applied, out _).Should().BeFalse("neither the old queued target nor collision signal may survive population");
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldResumePausedTurnAtItsOwnRateBeforeItsBufferedSuccessor(bool useMemoryPack)
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        var source = new NavTurning(context, Fixed64.One);
        source.RequestTurnDirection(Vector3d.Forward, Vector3d.Right, interpolation: Fixed64.Half);
        source.TrySimulateTurn(Vector3d.Zero, Vector3d.Zero, Vector3d.Forward,
            FixedQuaternion.Identity, out FixedQuaternion rotation).Should().BeTrue();
        source.TargetReached.Should().BeFalse();
        source.RequestTurnDirection(rotation.Rotate(Vector3d.Forward), Vector3d.Left,
            interpolation: Fixed64.One);
        source.CanTurn = false;
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        var target = new NavTurning(context, Fixed64.One);

        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        target.CanTurn.Should().BeFalse();
        target.TrySimulateTurn(Vector3d.Zero, Vector3d.Zero, rotation.Rotate(Vector3d.Forward),
            rotation, out _).Should().BeFalse();
        target.TargetReached.Should().BeFalse();
        FixedQuaternion right = FixedQuaternion.FromDirection(Vector3d.Right);
        target.TargetRotation.Should().Be(right);
        source.CanTurn = true;
        target.CanTurn = true;

        // A 90-degree turn halved each step reaches the arrival tolerance in about 20 steps.
        for (int frame = 0; frame < 32 && !source.TargetReached; frame++)
        {
            Vector3d forward = rotation.Rotate(Vector3d.Forward);
            source.TrySimulateTurn(Vector3d.Zero, Vector3d.Zero, forward,
                rotation, out FixedQuaternion expected).Should().BeTrue();
            target.TrySimulateTurn(Vector3d.Zero, Vector3d.Zero, forward,
                rotation, out FixedQuaternion actual).Should().BeTrue();
            if (frame == 0)
                actual.Should().Be(FixedQuaternion.Slerp(rotation, right, Fixed64.Half));
            actual.Should().Be(expected);
            target.TargetReached.Should().Be(source.TargetReached);
            rotation = actual;
        }
        rotation.Should().Be(right);
        target.TargetReached.Should().BeTrue();
        target.HasPendingTurn.Should().BeTrue();
        FixedQuaternion left = FixedQuaternion.FromDirection(Vector3d.Left);
        foreach (NavTurning turning in new[] { source, target })
        {
            turning.TrySimulateTurn(Vector3d.Zero, Vector3d.Zero, Vector3d.Right,
                rotation, out FixedQuaternion applied).Should().BeTrue();
            applied.Should().Be(left);
            turning.TargetReached.Should().BeTrue();
            turning.HasPendingTurn.Should().BeFalse();
        }
        target.TrySimulateTurn(Vector3d.Zero, Vector3d.Zero, Vector3d.Left,
            left, out _).Should().BeFalse("the buffered successor is consumed exactly once");
    }

    [Theory]
    [InlineData("TurnRate", -1, true)]
    [InlineData("ActiveInterpolation", -1, true)]
    [InlineData("ActiveInterpolation", 2, true)]
    [InlineData("PendingInterpolation", -1, true)]
    [InlineData("PendingInterpolation", 2, true)]
    [InlineData("ActiveInterpolation", 1, false)]
    [InlineData("PendingInterpolation", 1, false)]
    public void InvalidOrOrphanedTuning_ShouldLeaveTheLiveRequestIntact(
        string field, int value, bool hasRequests)
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        var source = new NavTurning(context, Fixed64.One);
        if (hasRequests)
        {
            source.RequestTurnDirection(Vector3d.Forward, Vector3d.Right, Fixed64.Half);
            source.TrySimulateTurn(Vector3d.Zero, Vector3d.Zero, Vector3d.Forward,
                FixedQuaternion.Identity, out _).Should().BeTrue();
            source.RequestTurnDirection(Vector3d.Forward, Vector3d.Backward, Fixed64.Half);
        }
        source.CanTurn = false;
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack: false);
        object invalid = SerializationUtility.SetPayloadValue(payload, false, (Fixed64)value, field);
        var target = new NavTurning(context, Fixed64.One);
        target.RequestTurnDirection(Vector3d.Forward, Vector3d.Left, Fixed64.One);

        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, invalid, false));

        target.Settings.Should().Be(TurnSettings.Interpolated(Fixed64.One / 8));
        target.TrySimulateTurn(Vector3d.Zero, Vector3d.Zero, Vector3d.Forward,
            FixedQuaternion.Identity, out FixedQuaternion applied).Should().BeTrue();
        applied.Should().Be(FixedQuaternion.FromDirection(Vector3d.Left));
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldRestoreCollisionSignalAndRetainShellCollisionPredicate(bool useMemoryPack)
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        bool allowTurn = false;
        var source = new NavTurning(context, Fixed64.One)
        {
            CanTurnOnCollision = () => allowTurn,
            Settings = TurnSettings.AngularSpeed(Fixed64.HalfPi)
        };
        source.NotifyCollision();
        source.TrySimulateTurn(Vector3d.Right, Vector3d.Zero, Vector3d.Forward,
            FixedQuaternion.Identity, out _).Should().BeFalse();
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        var target = new NavTurning(context, Fixed64.One);
        int predicateCalls = 0;
        Func<bool> predicate = () =>
        {
            predicateCalls++;
            return allowTurn;
        };
        target.CanTurnOnCollision = predicate;

        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        target.CanTurnOnCollision.Should().BeSameAs(predicate);
        target.Settings.Should().Be(source.Settings);
        target.TrySimulateTurn(Vector3d.Right, Vector3d.Zero, Vector3d.Forward,
            FixedQuaternion.Identity, out _).Should().BeFalse();
        target.TargetReached.Should().BeTrue();
        target.HasPendingTurn.Should().BeFalse();
        predicateCalls.Should().Be(1);
        allowTurn = true;
        source.TrySimulateTurn(Vector3d.Right, Vector3d.Zero, Vector3d.Forward,
            FixedQuaternion.Identity, out _).Should().BeFalse();
        target.TrySimulateTurn(Vector3d.Right, Vector3d.Zero, Vector3d.Forward,
            FixedQuaternion.Identity, out _).Should().BeFalse("the admitted collision turn is buffered first");
        predicateCalls.Should().Be(2);
        target.HasPendingTurn.Should().BeTrue();
        source.TrySimulateTurn(Vector3d.Right, Vector3d.Zero, Vector3d.Forward,
            FixedQuaternion.Identity, out FixedQuaternion expected).Should().BeTrue();
        target.TrySimulateTurn(Vector3d.Right, Vector3d.Zero, Vector3d.Forward,
            FixedQuaternion.Identity, out FixedQuaternion applied).Should().BeTrue();
        applied.Should().Be(expected);
        applied.Should().NotBe(FixedQuaternion.Identity);
        target.TargetRotation.Should().Be(FixedQuaternion.FromDirection(Vector3d.Right));
        predicateCalls.Should().Be(2, "consuming a buffered turn does not consult the collision predicate again");
    }
}
