using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Exercises independent control of a supported bend and authored changes of medium.</content>
public sealed partial class Navigator2DSupportTests
{
    [Theory]
    [InlineData(false, PathAlgorithm.AStar)]
    [InlineData(false, PathAlgorithm.FlowField)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, PathAlgorithm.AStar)]
    [InlineData(true, PathAlgorithm.FlowField)]
#endif
    public void StandaloneSideViewRestoresBetweenAnchorsWithFreshSupport(bool memoryPack, PathAlgorithm algorithm)
    {
        using var context = GuidedStepScene(flat: true);
        using var actor = new NavSteering2D(context, "side", Guid.Parse("ac64430a-8eb0-4215-a691-e829b5b1cac6"),
            At(default), Profile);
        Assert.Equal(NavigationGuideStatus.Success, actor.ApplySideViewGuidedTrekRequest(
            GuidedAddress(0), GuidedAddress(1), SideViewPolicy, algorithm, SideViewBudget));
        Frame();
        Frame();
        var checkpoint = Vector2d.Right * Fixed64.Eighth;
        Assert.Equal(checkpoint, actor.Pose.Center);
        actor.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        var saved = SerializationUtility.SerializeRecord(actor, memoryPack);
        Frame();
        Assert.NotEqual(checkpoint, actor.Pose.Center);
        SerializationUtility.PopulateRecord(actor, saved, memoryPack);
        Assert.Equal(checkpoint, actor.Pose.Center);
        Assert.Equal(NavigationStepOutcome.None, actor.LastStepOutcome);
        context.Simulate();
        Assert.Equal(checkpoint, actor.PrepareStep(Fixed64.Eighth));
        Assert.Equal(NavigationGuideStatus.Pending, actor.GuidanceStatus);
        Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
        actor.CommitStep(At(checkpoint));
        context.LateSimulate();
        bool rejoined = false;
        for (int i = 0; i < 128 && !actor.HasArrived; i++)
        {
            Frame();
            rejoined |= actor.Pose.Center == Vector2d.Zero;
        }
        Assert.True(rejoined);
        Assert.True(actor.HasArrived);
        Assert.Equal(Vector2d.Right, actor.Pose.Center);
        Assert.Equal(0, context.Guides.Scheduler.RetainedValidationInterestCount);

        static NavigationMotionResult2D At(Vector2d center) =>
            new(new NavigationPose2D(center, default), NavigationSupportStatus.Found,
                new NavigationSupport2D(center - Vector2d.Forward * Fixed64.Half, Vector2d.Forward, Fixed64.One));

        void Frame()
        {
            context.Simulate();
            actor.CommitStep(At(actor.PrepareStep(Fixed64.Eighth)));
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void RejectedReplacementPreservesAnUnclaimedSideViewGuide(PathAlgorithm algorithm)
    {
        using var context = GuidedStepScene(flat: true);
        using var host = new Host(context, settings: NavigationMotorSettings2D.SideView(Fixed64.Two));
        host.Sample(Ground);
        host.RefreshSupport();
        host.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        Assert.Equal(NavigationGuideStatus.Pending, ApplySideView(host, algorithm: algorithm));
        for (int i = 0; i < 32; i++)
        {
            context.Simulate();
            context.LateSimulate();
        }
        Assert.Equal(1, context.Guides.Scheduler.RetainedRequestCount);
        Assert.Equal(NavigationGuideStatus.InvalidStart, ApplySideView(host, descending: true, algorithm: algorithm));
        Assert.Equal(1, context.Guides.Scheduler.RetainedRequestCount);
        Assert.Equal(NavigationGuideStatus.Pending, host.GuidanceStatus);
        for (int i = 0; i < 32 && !host.HasArrived; i++)
        {
            context.Simulate();
            host.PrepareFrameMotion();
            host.Accept(host.Request.Target.Center, Ground);
            host.CommitFrameMotion();
            context.LateSimulate();
        }
        Assert.True(host.HasArrived);
        Assert.Equal(Vector2d.Right, host.Pose.Center);
        Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void StandaloneSteeringFollowsTheBendAndWaitsForTheSupportedAnchor(PathAlgorithm algorithm)
    {
        using var context = GuidedStepScene();
        using var steering = new NavSteering2D(context, "side", Guid.Parse("580def8b-00d4-4b0b-bec8-621fbc668d9c"),
            At(Vector2d.Zero), Profile);
        using var host = new Host(context, settings: NavigationMotorSettings2D.SideView(Fixed64.Two, (Fixed64)4));
        host.Sample(SupportAt(default));
        host.RefreshSupport();
        Assert.Equal(NavigationGuideStatus.Success, steering.ApplySideViewGuidedTrekRequest(
            GuidedAddress(0), GuidedAddress(1), SideViewPolicy, algorithm, SideViewBudget));
        Assert.Equal(NavigationGuideStatus.Success, ApplySideView(host, algorithm: algorithm));
        Assert.Equal(Fixed64.One + Fixed64.Quarter, steering.GuideCost);
        Assert.Equal(host.GuideCost, steering.GuideCost);

        // The bend is above the current support. Reach it before moving horizontally.
        Frame(default, default, stationary: true);
        Frame(Bend, default, stationary: true);
        Frame(Bend, Bend * Fixed64.Half, reject: true);
        Frame(Bend, Bend * Fixed64.Half);
        Frame(Bend, Bend);
        for (int i = 1; i <= 8; i++)
            Frame(HighAnchor, Bend + Vector2d.Right * (Fixed64.Eighth * i));

        static NavigationMotionResult2D At(Vector2d center)
        {
            var support = SupportAt(center);
            return new NavigationMotionResult2D(new NavigationPose2D(center, default),
                support.HasValue ? NavigationSupportStatus.Found : NavigationSupportStatus.NoSupport, support);
        }

        void Frame(Vector2d waypoint, Vector2d expected, bool stationary = false, bool reject = false)
        {
            context.Simulate();
            var origin = steering.Pose.Center;
            var proposal = steering.PrepareStep(stationary ? Fixed64.Zero : Fixed64.Eighth);
            host.PrepareFrameMotion(default(TrekRequest2D).WithRate(stationary ? TrekRate.Stationary : TrekRate.Fast));
            Assert.Equal(waypoint - origin, steering.PreparedHeading);
            Assert.Equal(host.Motor.PreparedTravelHeading, steering.PreparedHeading);
            Assert.Equal(expected, proposal);
            Assert.Equal(host.Request.Target.Center, proposal);
            Assert.Equal(origin, steering.Pose.Center);
            Assert.Equal(host.GuidanceStatus, steering.GuidanceStatus);

            var accepted = reject ? origin : proposal;
            var result = At(accepted);
            steering.CommitStep(result);
            host.Result = result;
            host.CommitFrameMotion();
            context.LateSimulate();
            Assert.Equal(accepted, steering.Pose.Center);
            Assert.Equal(host.Pose, steering.Pose);
            Assert.Equal(stationary && waypoint == Bend ? NavigationGuideStatus.Pending : NavigationGuideStatus.Success,
                steering.GuidanceStatus);
            Assert.Equal(host.GuidanceStatus, steering.GuidanceStatus);
            Assert.Equal(accepted == HighAnchor, steering.HasArrived);
            Assert.Equal(host.HasArrived, steering.HasArrived);
        }
    }

    [Theory]
    [InlineData(NavigationMode2D.TopDown, PathAlgorithm.FlowField)]
    [InlineData(NavigationMode2D.SideView, PathAlgorithm.AStar)]
    public void StandaloneActionsRequireTheCurrentInstructionAndAdmissibleLanding(
        NavigationMode2D mode, PathAlgorithm algorithm)
    {
        using var context = GuidedScene(MediaMap(mode, TraversalMedium.Gas));
        bool side = mode == NavigationMode2D.SideView;
        var profile = new NavigationAgentProfile2D(mode, Fixed64.Quarter, default, default, default,
            side ? Fixed64.Half : default, TraversalMedia.Solid | TraversalMedia.Gas, TraversalCapability.Fly);
        using var steering = new NavSteering2D(context, "side", Guid.Parse("dae29875-666a-4829-8c85-87d02f8f5cd0"),
            At(default, supported: true), profile);
        var old = Hold(0, 1, TraversalMedium.Gas);
        var takeoff = Hold(0, 1, TraversalMedium.Gas);
        if (side)
            Assert.Equal(NavigationGuideStatus.InvalidStart, steering.ApplySideViewGuidedTrekRequest(
                default, GuidedAddress(0), SideViewPolicy, algorithm, MediaBudget));
        else
            Assert.Equal(NavigationGuideStatus.InvalidEnd, steering.ApplyGuidedTrekRequest(
                default, SideViewPolicy, algorithm, MediaBudget));
        Assert.Equal(takeoff, steering.PendingTransition);
        Assert.Equal(old.Id, takeoff.Id);
        Assert.Equal(NavigationGuideStatus.Stale, steering.PrepareActionStep(old));
        Assert.Equal(NavigationGuideStatus.Stale, steering.CompletePendingTransition(old));
        Assert.Equal(NavigationGuideStatus.InvalidEnd, steering.CompletePendingTransition(takeoff, canFly: true));
        AcceptAction(takeoff, Vector2d.Right * Fixed64.Half);
        Assert.Equal(NavigationGuideStatus.InvalidEnd, steering.CompletePendingTransition(takeoff, canFly: true));
        Assert.Equal(NavigationStepOutcome.Clipped, steering.LastStepOutcome);
        AcceptAction(takeoff, takeoff.DestinationPosition);
        Assert.Equal(NavigationStepOutcome.Accepted, steering.LastStepOutcome);
        Assert.Equal(NavigationGuideStatus.InvalidEnd, steering.CompletePendingTransition(takeoff));
        Assert.Equal(TraversalMedium.Solid, steering.CurrentMedium);
        Assert.False(steering.HasArrived);
        Assert.Equal(NavigationGuideStatus.Success, steering.CompletePendingTransition(takeoff, canFly: true));
        Assert.Equal(TraversalMedium.Gas, steering.CurrentMedium);
        Assert.True(steering.HasArrived);

        var landing = Hold(1, 0, TraversalMedium.Solid);
        Assert.Equal(NavigationGuideStatus.InvalidStart, steering.PrepareActionStep(landing));
        if (side)
        {
            AcceptAction(landing, landing.DestinationPosition);
            Assert.Equal(NavigationGuideStatus.InvalidEnd, steering.CompletePendingTransition(landing));
            Assert.Equal(TraversalMedium.Gas, steering.CurrentMedium);
        }
        AcceptAction(landing, landing.DestinationPosition, supported: true);
        Assert.Equal(NavigationGuideStatus.Success, steering.CompletePendingTransition(landing));
        Assert.Equal(TraversalMedium.Solid, steering.CurrentMedium);
        Assert.True(steering.HasArrived);
        Assert.Null(steering.PendingTransition);
        Assert.Equal(NavigationGuideStatus.Stale, steering.CompletePendingTransition(landing));

        NavigationTransitionInstruction2D Hold(int from, int to, TraversalMedium destination)
        {
            var status = side
                ? steering.ApplySideViewGuidedTrekRequest(GuidedAddress(from), GuidedAddress(to), SideViewPolicy,
                    algorithm, MediaBudget, allowTransitions: true, destinationMedium: destination)
                : steering.ApplyGuidedTrekRequest(GuidedAddress(to), SideViewPolicy, algorithm, MediaBudget,
                    allowTransitions: true, destinationMedium: destination);
            Assert.Equal(NavigationGuideStatus.Success, status);
            context.Simulate();
            var origin = steering.Pose.Center;
            Assert.Equal(origin, steering.PrepareStep(Fixed64.Quarter, canFly: true));
            steering.CommitStep(At(origin, supported: from == 0));
            context.LateSimulate();
            Assert.Equal(NavigationGuideStatus.Pending, steering.GuidanceStatus);
            var action = steering.PendingTransition!.Value;
            Assert.Equal(GuidedAddress(from), action.SourceAddress);
            Assert.Equal(GuidedAddress(to), action.DestinationAddress);
            return action;
        }

        void AcceptAction(NavigationTransitionInstruction2D action, Vector2d center, bool supported = false)
        {
            context.Simulate();
            Assert.Equal(NavigationGuideStatus.Success, steering.PrepareActionStep(action, canFly: true));
            steering.CommitStep(At(center, supported));
            context.LateSimulate();
            Assert.Equal(center, steering.Pose.Center);
            Assert.Equal(action, steering.PendingTransition!.Value);
        }

        NavigationMotionResult2D At(Vector2d center, bool supported)
        {
            var pose = new NavigationPose2D(center, default);
            if (!side)
                return new NavigationMotionResult2D(pose, NavigationSupportStatus.NotApplicable);
            return supported ? new NavigationMotionResult2D(pose, NavigationSupportStatus.Found, Ground)
                : new NavigationMotionResult2D(pose, NavigationSupportStatus.NoSupport);
        }
    }

    [Fact]
    public void StandaloneSteeringWaitsForFreshWaterBeforeCompletingEntry()
    {
        using var context = GuidedScene(MediaMap(NavigationMode2D.TopDown, TraversalMedium.Liquid));
        var profile = new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Quarter, default, default, default,
            default, TraversalMedia.Solid | TraversalMedia.Liquid, TraversalCapability.Swim);
        var initial = new NavigationMotionResult2D(default, NavigationSupportStatus.NotApplicable);
        using var steering = new NavSteering2D(context, "side", Guid.Parse("7aad7d60-0a8a-497b-b72c-4ae03c52d688"),
            initial, profile);
        Assert.Equal(NavigationGuideStatus.Success, steering.ApplyGuidedTrekRequest(UpperVolume, SideViewPolicy,
            PathAlgorithm.AStar, MediaBudget, allowTransitions: true, destinationMedium: TraversalMedium.Liquid));
        context.Simulate();
        steering.PrepareStep(Fixed64.One);
        steering.CommitStep(initial);
        context.LateSimulate();
        var enter = steering.PendingTransition!.Value;
        var wet = NavigationWaterContact2D.TopDown(false);
        var landing = new NavigationMotionResult2D(new NavigationPose2D(enter.DestinationPosition, default),
            NavigationSupportStatus.NotApplicable, water: wet);
        context.Simulate();
        Assert.Equal(NavigationGuideStatus.Success, steering.PrepareActionStep(enter));
        steering.CommitStep(landing);
        context.LateSimulate();
        for (int i = 0; i < 2; i++)
        {
            context.Simulate();
            context.LateSimulate();
        }
        Assert.Equal(NavigationGuideStatus.InvalidEnd, steering.CompletePendingTransition(enter));
        Assert.Throws<ArgumentException>(() => steering.RefreshSupport(initial));
        steering.RefreshSupport(landing);
        Assert.Equal(NavigationGuideStatus.Success, steering.CompletePendingTransition(enter));
        context.Simulate();
        // Accept the new medium's entry anchor before starting its first moving leg.
        Assert.Equal(enter.DestinationPosition, steering.PrepareStep(Fixed64.Half));
        steering.CommitStep(landing);
        context.LateSimulate();
        context.Simulate();
        var target = steering.PrepareStep(Fixed64.Half);
        Assert.Equal(Vector2d.Forward, steering.PreparedHeading);
        Assert.Equal(Vector2d.Right + Vector2d.Forward * Fixed64.Half, target);
        steering.CommitStep(new NavigationMotionResult2D(new NavigationPose2D(target, default),
            NavigationSupportStatus.NotApplicable, water: NavigationWaterContact2D.Dry));
        context.LateSimulate();
        Assert.Equal(NavigationGuideStatus.Pending, steering.GuidanceStatus);
        Assert.False(steering.HasArrived);
    }

    [Theory]
    [InlineData(true, NavigationGuideStatus.CostOverflow)]
    [InlineData(false, NavigationGuideStatus.NoPath)]
    public void StandaloneSteeringHoldsAnUnprovedFlightLeg(bool overflow, NavigationGuideStatus expected)
    {
        using var context = GuidedScene(MediaMap(NavigationMode2D.TopDown, TraversalMedium.Gas));
        var profile = new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Quarter, default, default,
            default, default, TraversalMedia.Gas, TraversalCapability.Fly);
        var start = new NavigationPose2D(Vector2d.Right, Fixed64.Zero);
        using var steering = new NavSteering2D(context, "side", Guid.Parse("9055b41f-9a35-4e4b-ba77-b89085568ac9"),
            new NavigationMotionResult2D(start, NavigationSupportStatus.NotApplicable), profile, TraversalMedium.Gas);
        Assert.Equal(NavigationGuideStatus.Success, steering.ApplyGuidedTrekRequest(UpperVolume, SideViewPolicy,
            PathAlgorithm.AStar, MediaBudget));
        context.Simulate();
        Assert.Equal(start.Center, steering.PrepareStep(Fixed64.One));
        Assert.Equal(NavigationGuideStatus.Pending, steering.GuidanceStatus);
        var outside = new NavigationPose2D(new Vector2d(overflow ? Fixed64.MinValue : (Fixed64)(-10), default), default);
        steering.CommitStep(new NavigationMotionResult2D(outside, NavigationSupportStatus.NotApplicable));
        context.LateSimulate();

        context.Simulate();
        Assert.Equal(outside.Center, steering.PrepareStep(Fixed64.One, canFly: true));
        Assert.Equal(expected, steering.GuidanceStatus);
        steering.AbortStep();
        context.LateSimulate();
    }

    [Fact]
    public void AClippedFlightToTheFinalWaypointMustFinishTheRemainingDistance()
    {
        using var context = GuidedScene(MediaMap(NavigationMode2D.TopDown, TraversalMedium.Gas));
        var profile = new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Quarter, default, default,
            default, default, TraversalMedia.Gas, TraversalCapability.Fly);
        var start = Vector2d.Right;
        var goal = start + Vector2d.Forward;
        using var steering = new NavSteering2D(context, "side", Guid.Parse("9055b41f-9a35-4e4b-ba77-b89085568ac9"),
            At(start), profile, TraversalMedium.Gas);
        Assert.Equal(NavigationGuideStatus.Success, steering.ApplyGuidedTrekRequest(UpperVolume, SideViewPolicy,
            PathAlgorithm.AStar, MediaBudget));
        context.Simulate();
        Assert.Equal(start, steering.PrepareStep(Fixed64.One, canFly: true));
        steering.CommitStep(At(start));
        context.LateSimulate();
        context.Simulate();
        Assert.Equal(goal, steering.PrepareStep(Fixed64.One, canFly: true));
        steering.CommitStep(At(start + Vector2d.Forward * Fixed64.Half));
        context.LateSimulate();
        Assert.Equal(NavigationStepOutcome.Clipped, steering.LastStepOutcome);
        Assert.False(steering.HasArrived);
        context.Simulate();
        Assert.Equal(goal, steering.PrepareStep(Fixed64.One, canFly: true));
        steering.CommitStep(At(goal));
        context.LateSimulate();
        Assert.True(steering.HasArrived);

        static NavigationMotionResult2D At(Vector2d center) =>
            new(new NavigationPose2D(center, default), NavigationSupportStatus.NotApplicable);
    }

    [Fact]
    public void GuidedFlightHoldsAnUnrepresentableReturnLegAfterHostDrift()
    {
        using var context = GuidedScene(MediaMap(NavigationMode2D.TopDown, TraversalMedium.Gas));
        context.SetFrameRate(1);
        using var host = MediaHost(context, NavigationMode2D.TopDown, TraversalMedium.Gas, Vector2d.Right);
        Assert.Equal(NavigationGuideStatus.Success, host.ApplyGuidedTrekRequest(UpperVolume, SideViewPolicy,
            PathAlgorithm.AStar, MediaBudget));

        // Each accepted displacement and velocity fits. The full return leg does not.
        var outside = new Vector2d(Fixed64.MinValue, default);
        Drift(outside * Fixed64.Half);
        Drift(outside);
        Drift(outside);
        context.Simulate();
        host.PrepareFrameMotion(default(TrekRequest2D).WithFlightPermission(true));
        Assert.Equal(NavigationGuideStatus.CostOverflow, host.GuidanceStatus);
        Assert.Equal(Vector2d.Zero, host.Steering.PreparedHeading);
        Assert.Equal(outside, host.Request.Target.Center);
        host.AbortFrameMotion();
        context.LateSimulate();

        void Drift(Vector2d center)
        {
            context.Simulate();
            host.PrepareFrameMotion();
            host.Result = new NavigationMotionResult2D(new NavigationPose2D(center, default), NavigationSupportStatus.NotApplicable);
            host.CommitFrameMotion();
            context.LateSimulate();
        }
    }
}
