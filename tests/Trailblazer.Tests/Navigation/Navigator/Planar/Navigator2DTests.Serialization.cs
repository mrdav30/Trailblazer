using System;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DTests
{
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
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(host.Steering, saved, memoryPack));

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
        Assert.Equal(Vector2d.Zero, direct.PrepareStep(Fixed64.One));
        direct.CommitStep(At(default));
        Assert.Equal(2, scheduler.RetainedRequestCount);
        for (int i = 0; i < 128 && !host.HasArrived; i++)
        {
            context.Simulate();
            direct.PrepareStep(Fixed64.Quarter);
            host.PrepareFrameMotion();
            direct.CommitStep(At(default));
            host.Accept(host.Request.Target.Center);
            host.CommitFrameMotion();
            context.LateSimulate();
        }
        Assert.True(host.HasArrived);
        Assert.False(direct.HasArrived);
        Assert.Equal(0, scheduler.RetainedRequestCount);
        context.Simulate();
        Assert.Equal(Vector2d.Right, direct.PrepareStep(Fixed64.One));
        direct.CommitStep(At(Vector2d.Right));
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
        navigator.PrepareFrameMotion();
        navigator.Accept(Vector2d.Zero);
        navigator.CommitFrameMotion();
        context.LateSimulate();

        object payload = SerializationUtility.SerializeRecord(navigator, memoryPack);
        SerializationUtility.PopulateRecord(navigator, payload, memoryPack);
        Assert.Throws<InvalidOperationException>(() => navigator.PrepareFrameMotion());

        context.Simulate();
        navigator.PrepareFrameMotion();
        navigator.Accept(navigator.Request.Target.Center);
        navigator.CommitFrameMotion();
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
        navigator.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget, groupId: 7)
            .Should().Be(NavigationGuideStatus.Pending);
        context.Guides.Scheduler.RetainedRequestCount.Should().Be(1);
        object pending = SerializationUtility.SerializeRecord(navigator, memoryPack);
        int selections = 0;
        navigator.SelectGuidedRate = (_, rate) =>
        {
            Assert.Equal(TrekRate.Fast, rate);
            return ++selections == 1 ? TrekRate.Stationary : rate;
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
            navigator.PrepareFrameMotion();
            navigator.Accept(navigator.Request.Target.Center);
            navigator.CommitFrameMotion();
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
            navigator.PrepareFrameMotion();
            navigator.Accept(navigator.Request.Target.Center);
            navigator.CommitFrameMotion();
            context.LateSimulate();
        }

        navigator.HasArrived.Should().BeTrue();
        (navigator.Pose.Center - blockedCenter).Magnitude.Should().Be(Fixed64.One);
    }
}
