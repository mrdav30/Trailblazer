using System;
using Chronicler;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void RestoreOnlyResumesCommittedProgress(bool acceptedSource, bool pushedPastTarget, bool movedWhileWaiting)
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, default, Fixed64.Quarter);
        var checkpoint = Vector2d.Right * Fixed64.Quarter;
        using var actor = new NavSteering2D(context, "plane", Guid.Parse("52b85b56-8126-4215-9234-5e91bcba4fe3"),
            At(acceptedSource ? default : checkpoint), host.NavigationProfile);
        Assert.Equal(NavigationGuideStatus.Success, actor.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key,
            PathAlgorithm.AStar, Budget));
        if (acceptedSource)
        {
            Step(Fixed64.Quarter, default, default);
            var distance = pushedPastTarget ? Fixed64.Eighth : Fixed64.Half;
            Step(distance, Vector2d.Right * distance, checkpoint);
        }

        // Four ways to reach the same quarter-cell checkpoint. A clipped step can continue.
        // Spawning off-center, overshooting and a later push still require the source.
        if (movedWhileWaiting)
            actor.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        var saved = SerializationUtility.SerializeRecord(actor, false);
        SerializationUtility.PopulateRecord(actor, saved, false);
        if (movedWhileWaiting)
        {
            var pushed = Vector2d.Right * Fixed64.Eighth;
            Step(Fixed64.Quarter, checkpoint, pushed);
            for (int i = 0; i < 32 && actor.Pose.Center == pushed; i++)
            {
                context.Simulate();
                var target = actor.Simulate(Fixed64.Quarter);
                actor.LateSimulate(At(target));
                context.LateSimulate();
            }
            Assert.Equal(Vector2d.Zero, actor.Pose.Center);
            return;
        }
        var next = acceptedSource && !pushedPastTarget ? checkpoint + checkpoint : Vector2d.Zero;
        Step(Fixed64.Quarter, next, next);

        void Step(Fixed64 limit, Vector2d expected, Vector2d accepted)
        {
            context.Simulate();
            Assert.Equal(expected, actor.Simulate(limit));
            actor.LateSimulate(At(accepted));
            context.LateSimulate();
        }

        static NavigationMotionResult2D At(Vector2d center) =>
            new(new NavigationPose2D(center, default), NavigationSupportStatus.NotApplicable);
    }

    [Theory]
    [InlineData(false, PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate)]
    [InlineData(false, PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled)]
    [InlineData(false, PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate)]
    [InlineData(false, PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate)]
    [InlineData(true, PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled)]
    [InlineData(true, PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate)]
    [InlineData(true, PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled)]
#endif
    public void RestoredWalkerContinuesInsideTheFirstSolidLeg(bool memoryPack, PathAlgorithm algorithm,
        NavigationAcquisitionMode mode)
    {
        using var original = CreateScene(portal: false);
        using var walker = new Host(original, default, Fixed64.Quarter, modules: NavigatorModules.Steering);
        walker.ConfigureAcquisitionMode(mode);
        walker.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, algorithm, Budget);
        var quarter = Vector2d.Right * Fixed64.Quarter;
        for (int i = 0; i < 32 && walker.Pose.Center == default; i++)
            Step(original, walker);
        Assert.Equal(quarter, walker.Pose.Center);
        var saved = SerializationUtility.SerializeRecord(walker, memoryPack);
        Step(original, walker);
        Assert.Equal(quarter + quarter, walker.Pose.Center);

        using var restored = CreateScene(portal: false);
        using var copy = new Host(restored, default, Fixed64.Quarter, modules: NavigatorModules.Steering);
        var invalid = SerializationUtility.SetPayloadValue(saved, memoryPack, true, "Trek", "Arrived");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(copy, invalid, memoryPack));
        Assert.Equal(default, copy.Pose.Center);
        SerializationUtility.PopulateRecord(copy, saved, memoryPack);
        var pending = SerializationUtility.SerializeRecord(copy, memoryPack);
        SerializationUtility.PopulateRecord(copy, pending, memoryPack);
        Assert.Equal(quarter, copy.Pose.Center);
        for (int i = 0; i < 32 && copy.Pose.Center == quarter; i++)
            Step(restored, copy);
        Assert.Equal(walker.Pose.Center, copy.Pose.Center);
        Assert.False(copy.HasArrived);
        Step(restored, copy);
        Step(restored, copy);
        Assert.True(copy.HasArrived);
        Assert.Equal(Vector2d.Right, copy.Pose.Center);

        static void Step(TrailblazerWorldContext context, Host actor)
        {
            context.Simulate();
            actor.Simulate(Fixed64.Quarter);
            actor.Accept(actor.Request.Target.Center);
            actor.LateSimulate();
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void LocalSteeringTuningRoundTripsWithItsOwner(bool memoryPack)
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, default, Fixed64.Quarter);
        using var direct = new NavSteering2D(context, "plane", Guid.Parse("52b85b56-8126-4215-9234-5e91bcba4fe3"),
            new NavigationMotionResult2D(host.Pose, NavigationSupportStatus.NotApplicable), host.NavigationProfile);
        RoundTrip(direct, direct);
        RoundTrip(host, host.Steering!);

        void RoundTrip(IRecordable owner, NavSteering2D steering)
        {
            var weights = new GroupBehaviorWeights
            {
                Separation = Fixed64.Two,
                Alignment = Fixed64.Quarter,
                Cohesion = Fixed64.Half,
                Avoidance = Fixed64.One
            };
            var defaults = SerializationUtility.SerializeRecord(owner, memoryPack);
            steering.GroupFactor = (Fixed64)7;
            steering.AvoidFactor = (Fixed64)4;
            steering.BehaviorWeights = weights;
            var tuned = SerializationUtility.SerializeRecord(owner, memoryPack);

            SerializationUtility.PopulateRecord(owner, defaults, memoryPack);
            Assert.Equal((Fixed64)10, steering.GroupFactor);
            Assert.Equal((Fixed64)3, steering.AvoidFactor);
            Assert.Equal(default(GroupBehaviorWeights), steering.BehaviorWeights);

            SerializationUtility.PopulateRecord(owner, tuned, memoryPack);
            Assert.Equal((Fixed64)7, steering.GroupFactor);
            Assert.Equal((Fixed64)4, steering.AvoidFactor);
            Assert.Equal(weights, steering.BehaviorWeights);
        }
    }

    [Theory]
    [InlineData("GroupFactor")]
    [InlineData("AvoidFactor")]
    public void NegativeLocalSteeringFactorPreservesLiveTuningAndPendingRequest(string member)
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, default, Fixed64.Quarter);
        var steering = host.Steering!;
        steering.GroupFactor = (Fixed64)7;
        steering.AvoidFactor = (Fixed64)4;
        var saved = SerializationUtility.SerializeRecord(host, false);
        var invalid = SerializationUtility.SetPayloadValue(saved, false, Fixed64.FromRaw(-1), member);

        steering.GroupFactor = Fixed64.Two;
        steering.AvoidFactor = Fixed64.One;
        var weights = new GroupBehaviorWeights { Avoidance = Fixed64.Half };
        steering.BehaviorWeights = weights;
        host.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        Assert.Equal(NavigationGuideStatus.Pending,
            host.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget));

        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(host, invalid, false));
        Assert.Equal(Fixed64.Two, steering.GroupFactor);
        Assert.Equal(Fixed64.One, steering.AvoidFactor);
        Assert.Equal(weights, steering.BehaviorWeights);
        Assert.Equal(NavigationGuideStatus.Pending, host.GuidanceStatus);
        Assert.Equal(1, context.Guides.Scheduler.RetainedRequestCount);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void TwoActorsReplayTheirOrdersWithoutKeepingTheLastFrameOverride(bool memoryPack)
    {
        using var context = CreateScene(portal: false);
        using var first = new Host(context, default, Fixed64.Quarter);
        using var second = new Host(context, Vector2d.Forward, Fixed64.Quarter, alternateId: true, speed: (Fixed64)8);
        var escort = TrekSpeed.FromUnitsPerSecond((Fixed64)3);
        Assert.Throws<InvalidOperationException>(() => first.SetGuidedTrekSpeed(escort));
        Assert.Equal(NavigationGuideStatus.Success,
            first.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget, speed: TrekSpeed.Slow));
        Assert.Equal(NavigationGuideStatus.Success,
            second.ApplyGuidedTrekRequest(Cell(1, 1), Policy.Key, PathAlgorithm.AStar, Budget, speed: TrekSpeed.Moderate));
        first.SetGuidedTrekSpeed(escort);
        first.Motor!.SpeedMultiplier = Fixed64.Half;
        Assert.Equal(NavigationGuideStatus.InvalidEnd,
            first.ApplyGuidedTrekRequest(Cell(1000, 0), Policy.Key, PathAlgorithm.AStar, Budget, speed: TrekSpeed.Fast));
        StepPair(default, default, default); // Accept the two source anchors.
        first.SelectGuidedSpeed = (_, speed) =>
        {
            Assert.Equal(TrekSpeed.Fast, speed);
            return TrekSpeed.Stationary;
        };
        StepPair(default(TrekRequest2D).WithSpeed(TrekSpeed.Fast), default(TrekRequest2D).WithSpeed(TrekSpeed.Stationary), default);
        var a = SerializationUtility.SerializeRecord(first, memoryPack);
        var b = SerializationUtility.SerializeRecord(second, memoryPack);
        first.SelectGuidedSpeed = null;
        var expected = new Vector2d(Fixed64.FromFraction(3, 32), Fixed64.Quarter);
        StepPair(default, default, expected);

        // A failed restore must leave committed motion and the current route intact.
        var incomplete = SerializationUtility.RemovePayloadEntry(a, memoryPack, "RequestedSpeed");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(first, incomplete, memoryPack));
        Assert.Equal(expected.X, first.Pose.Center.X);
        Assert.Equal(NavigationGuideStatus.Success, first.GuidanceStatus);
        first.Motor.SpeedMultiplier = Fixed64.One;
        first.SetGuidedTrekSpeed(TrekSpeed.Stationary);
        second.SetGuidedTrekSpeed(TrekSpeed.Fast);
        first.SelectGuidedSpeed = (_, speed) =>
        {
            Assert.Equal(escort, speed);
            return speed;
        };
        SerializationUtility.PopulateRecord(first, a, memoryPack);
        SerializationUtility.PopulateRecord(second, b, memoryPack);
        Assert.Equal(Fixed64.Half, first.Motor.SpeedMultiplier);
        StepPair(default, default, default);
        StepPair(default, default, expected);

        void StepPair(TrekRequest2D aInput, TrekRequest2D bInput, Vector2d travel)
        {
            context.Simulate();
            first.Simulate(aInput);
            second.Simulate(bInput);
            Assert.Throws<InvalidOperationException>(() => first.SetGuidedTrekSpeed(TrekSpeed.Fast));
            Assert.Equal(first.Pose.Center + Vector2d.Right * travel.X, first.Request.Target.Center);
            Assert.Equal(second.Pose.Center + Vector2d.Right * travel.Y, second.Request.Target.Center);
            first.Accept(first.Request.Target.Center);
            second.Accept(second.Request.Target.Center);
            first.LateSimulate();
            second.LateSimulate();
            context.LateSimulate();
            Assert.Equal(travel * (Fixed64)16, new Vector2d(first.Velocity.X, second.Velocity.X));
        }
    }

    [Theory]
    [InlineData(false, PathAlgorithm.AStar)]
    [InlineData(false, PathAlgorithm.FlowField)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, PathAlgorithm.AStar)]
    [InlineData(true, PathAlgorithm.FlowField)]
#endif
    public void StandaloneCheckpointReacquiresWithIndependentCursors(bool memoryPack, PathAlgorithm algorithm)
    {
        using var context = CreateScene(false);
        using var host = new Host(context, default, Fixed64.Quarter);
        var id = Guid.Parse("52b85b56-8126-4215-9234-5e91bcba4fe3");
        var scheduler = context.Guides.Scheduler;
        object saved;
        using (var original = new NavSteering2D(context, "plane", id, At(default), host.NavigationProfile))
        {
            original.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
            Assert.Equal(NavigationGuideStatus.Pending,
                original.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, algorithm, Budget, groupId: 0));
            saved = SerializationUtility.SerializeRecord(original, memoryPack);
            Assert.Equal(1, scheduler.RetainedRequestCount);
        }
        Assert.Equal(0, scheduler.RetainedRequestCount);
        using var direct = new NavSteering2D(context, "plane", id, At(Vector2d.Right), host.NavigationProfile);
        Assert.Equal(NavigationGuideStatus.Success,
            direct.ApplyGuidedTrekRequest(Cell(0, 0), Policy.Key, algorithm, Budget));
        var bad = SerializationUtility.SetPayloadValue(saved, memoryPack, -2, "Trek", "MovementGroupId");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(direct, bad, memoryPack));
        Assert.Equal(Vector2d.Right, direct.Pose.Center);
        Assert.Equal(NavigationGuideStatus.Success, direct.GuidanceStatus);
        Assert.Equal(Fixed64.One, direct.GuideCost);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(host.Steering!, saved, memoryPack));

        SerializationUtility.PopulateRecord(direct, saved, memoryPack);
        Assert.Equal(Vector2d.Zero, direct.Pose.Center);
        Assert.Equal(0, direct.MovementGroupId);
        var tilted = SerializationUtility.SetPayloadValue(saved, memoryPack, Fixed64.Pi, "RotationRadians");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(direct, tilted, memoryPack));
        Assert.Equal(NavigationStepOutcome.None, direct.LastStepOutcome);
        Assert.Equal(NavigationAcquisitionMode.Scheduled, direct.AcquisitionMode);
        Assert.Equal(0, scheduler.RetainedRequestCount);
        host.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        Assert.Equal(NavigationGuideStatus.Pending, host.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, algorithm, Budget));
        // Reacquire before advancing the world so both actors enter the same frozen cohort.
        Assert.Equal(Vector2d.Zero, direct.Simulate(Fixed64.One));
        direct.LateSimulate(At(default));
        Assert.Equal(2, scheduler.RetainedRequestCount);
        for (int i = 0; i < 128 && !host.HasArrived; i++)
        {
            context.Simulate();
            direct.Simulate(Fixed64.Quarter);
            host.Simulate();
            direct.LateSimulate(At(default));
            host.Accept(host.Request.Target.Center);
            host.LateSimulate();
            context.LateSimulate();
        }
        Assert.True(host.HasArrived);
        Assert.False(direct.HasArrived);
        Assert.Equal(0, scheduler.RetainedRequestCount);
        context.Simulate();
        Assert.Equal(Vector2d.Right, direct.Simulate(Fixed64.One));
        direct.LateSimulate(At(Vector2d.Right));
        context.LateSimulate();
        Assert.True(direct.HasArrived);
        Assert.Equal(-1, direct.MovementGroupId);

        static NavigationMotionResult2D At(Vector2d center) =>
            new(new NavigationPose2D(center, default), NavigationSupportStatus.NotApplicable);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void PopulationKeepsTheCurrentFrameConsumed(bool memoryPack)
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        context.Simulate();
        navigator.Simulate();
        navigator.Accept(Vector2d.Zero);
        navigator.LateSimulate();
        context.LateSimulate();

        object payload = SerializationUtility.SerializeRecord(navigator, memoryPack);
        SerializationUtility.PopulateRecord(navigator, payload, memoryPack);
        Assert.Throws<InvalidOperationException>(() => navigator.Simulate());

        context.Simulate();
        navigator.Simulate();
        navigator.Accept(navigator.Request.Target.Center);
        navigator.LateSimulate();
        context.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RejectedOffGridTrekDoesNotProduceAnUnloadableRecord(bool memoryPack)
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        navigator.ApplyGuidedTrekRequest(Cell(1000, 0), Policy.Key, PathAlgorithm.AStar, Budget)
            .Should().Be(NavigationGuideStatus.InvalidEnd);

        object payload = SerializationUtility.SerializeRecord(navigator, memoryPack);
        navigator.GuidanceStatus.Should().Be(NavigationGuideStatus.InvalidEnd);
        SerializationUtility.PopulateRecord(navigator, payload, memoryPack);
        navigator.GuidanceStatus.Should().BeNull();
    }

    [Fact]
    public void PublishedTrekRemainsDurableDuringSnapshotPressure()
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        var store = context.Pathing.NavigationGraphStore;
        object payload;
        store.MarkSafetyPending();
        try
        {
            navigator.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget)
                .Should().Be(NavigationGuideStatus.CapacityExceeded);
            payload = SerializationUtility.SerializeRecord(navigator, false);
        }
        finally
        {
            store.ClearSafetyPending();
        }

        SerializationUtility.PopulateRecord(navigator, payload, false);
        navigator.GuidanceStatus.Should().Be(NavigationGuideStatus.Pending);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void TopDownTrekAndArrivalRoundTripWithoutKeepingScheduledOwnership(bool memoryPack)
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        navigator.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        var numeric = TrekSpeed.FromUnitsPerSecond((Fixed64)4);
        navigator.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget, groupId: 7, speed: numeric)
            .Should().Be(NavigationGuideStatus.Pending);
        context.Guides.Scheduler.RetainedRequestCount.Should().Be(1);
        object pending = SerializationUtility.SerializeRecord(navigator, memoryPack);
        int selections = 0;
        navigator.SelectGuidedSpeed = (_, speed) =>
        {
            Assert.Equal(numeric, speed);
            return ++selections == 1 ? TrekSpeed.Stationary : speed;
        };
        SerializationUtility.PopulateRecord(navigator, pending, memoryPack);
        navigator.MovementGroupId.Should().Be(7);
        navigator.AcquisitionMode.Should().Be(NavigationAcquisitionMode.Scheduled);
        context.Guides.Scheduler.RetainedRequestCount.Should().Be(0);
        for (int frame = 0; frame < 128 && !navigator.HasArrived; frame++)
            Step();
        navigator.HasArrived.Should().BeTrue();
        navigator.Pose.Center.Should().Be(Vector2d.Right);
        Assert.Equal(5, selections);
        Assert.Throws<InvalidOperationException>(() => navigator.SetGuidedTrekSpeed(TrekSpeed.Fast));
        object arrived = SerializationUtility.SerializeRecord(navigator, memoryPack);
        SerializationUtility.PopulateRecord(navigator, arrived, memoryPack);
        navigator.HasArrived.Should().BeTrue();
        navigator.MovementGroupId.Should().Be(-1);
        Step();
        navigator.Pose.Center.Should().Be(Vector2d.Right);
        context.Guides.Scheduler.RetainedRequestCount.Should().Be(0);

        void Step()
        {
            context.Simulate();
            navigator.Simulate();
            navigator.Accept(navigator.Request.Target.Center);
            navigator.LateSimulate();
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void TopDownPopulationReacquiresAReachableApproachToTheBlockedRequestedCell(bool memoryPack)
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        navigator.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        var blockedCenter = new Vector2d(2, 0);
        navigator.ApplyGuidedTrekRequest(Cell(2, 0), Policy.Key, PathAlgorithm.AStar, Budget,
            groupId: 9, arrivalRadius: Fixed64.One).Should().Be(NavigationGuideStatus.Pending);
        Assert.Equal(9, navigator.MovementGroupId);
        object pending = SerializationUtility.SerializeRecord(navigator, memoryPack);
        SerializationUtility.PopulateRecord(navigator, pending, memoryPack);
        context.Guides.Scheduler.RetainedRequestCount.Should().Be(0);

        for (int frame = 0; frame < 128 && !navigator.HasArrived; frame++)
        {
            context.Simulate();
            navigator.Simulate();
            navigator.Accept(navigator.Request.Target.Center);
            navigator.LateSimulate();
            context.LateSimulate();
        }

        navigator.HasArrived.Should().BeTrue();
        (navigator.Pose.Center - blockedCenter).Magnitude.Should().Be(Fixed64.One);
    }
}
