using System;
using FixedMathSharp;
using GridForge.Grids;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Compares a host-driven top-down vehicle with the integrated controller.</content>
public sealed partial class Navigator2DTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void FullQueuePreservesTheExistingTicketUntilAdmissionSucceeds(PathAlgorithm algorithm)
    {
        using var context = CreateScene(false, settings: PlanarSchedulingTestSettings.Create(
            new NavigationSchedulingSettings(maxRetainedRequests: 1)));
        using var actor = new Host(context, default, Fixed64.Quarter);
        actor.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        Assert.Equal(NavigationGuideStatus.Pending, actor.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, algorithm, Budget));
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, actor.ApplyGuidedTrekRequest(Cell(1, 1), Policy.Key, algorithm, Budget));
        Assert.Equal(1, context.Guides.Scheduler.RetainedRequestCount);
        Assert.Equal(NavigationGuideStatus.Pending, actor.GuidanceStatus);
        for (int i = 0; i < 128 && !actor.HasArrived; i++)
            Step(context, actor);
        Assert.True(actor.HasArrived);
        Assert.Equal(Vector2d.Right, actor.Pose.Center);
        Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);

        // Admission is the handoff. A later endpoint failure belongs to this new request.
        Assert.Equal(NavigationGuideStatus.Pending, actor.ApplyGuidedTrekRequest(Cell(1000, 0), Policy.Key, algorithm, Budget));
        Assert.False(actor.HasArrived);
        for (int i = 0; i < 128 && actor.GuidanceStatus == NavigationGuideStatus.Pending; i++)
            Step(context, actor);
        Assert.Equal(NavigationGuideStatus.InvalidEnd, actor.GuidanceStatus);
        Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
    }

    [Fact]
    public void TerminalFirstRefusalKeepsNoGroupOrDurableIntent()
    {
        using var context = CreateScene(false);
        using var actor = new Host(context, default, Fixed64.Quarter);
        Assert.Equal(NavigationGuideStatus.InvalidEnd,
            actor.ApplyGuidedTrekRequest(Cell(1000, 0), Policy.Key, PathAlgorithm.AStar, Budget, 8));
        Assert.Equal(-1, actor.MovementGroupId);
        Assert.Equal(NavigationGuideStatus.InvalidEnd, actor.GuidanceStatus);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void StandaloneSteeringRetriesTheBlockedLegAndTurnsAtTheCorner(PathAlgorithm algorithm)
    {
        using var context = CreateScene(portal: false);
        var start = Vector2d.Right;
        var corner = start + Vector2d.Forward;
        var end = corner + Vector2d.Right;
        var goal = Cell(2, 1);
        var profile = new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Quarter,
            default, default, default, default, TraversalMedia.Solid, TraversalCapability.None);
        using var steering = new NavSteering2D(context, "plane", Guid.Parse("ae79ca52-99e1-467c-90cb-aa55b4ede410"),
            At(start), profile);
        using var host = new Host(context, start, profile.Radius);
        Assert.Equal(NavigationGuideStatus.Success, steering.ApplyGuidedTrekRequest(goal, Policy.Key, algorithm, Budget));
        Assert.Equal(NavigationGuideStatus.Success, host.ApplyGuidedTrekRequest(goal, Policy.Key, algorithm, Budget));
        Assert.Equal(Fixed64.Two, steering.GuideCost);
        Assert.Equal(host.GuideCost, steering.GuideCost);

        // Cell (2, 0) is blocked. Read the first leg at rest, then reject its first proposal.
        Frame(start, start, stationary: true);
        Frame(corner, start, stationary: true);
        Frame(corner, start + Vector2d.Forward * Fixed64.Quarter, reject: true);
        for (int i = 1; i <= 4; i++)
            Frame(corner, start + Vector2d.Forward * (Fixed64.Quarter * i));
        for (int i = 1; i <= 4; i++)
            Frame(end, corner + Vector2d.Right * (Fixed64.Quarter * i));

        static NavigationMotionResult2D At(Vector2d center) =>
            new(new NavigationPose2D(center, default), NavigationSupportStatus.NotApplicable);

        void Frame(Vector2d waypoint, Vector2d expected, bool stationary = false, bool reject = false)
        {
            context.Simulate();
            var origin = steering.Pose.Center;
            var proposal = steering.Simulate(stationary ? Fixed64.Zero : Fixed64.Quarter);
            host.Simulate(default(TrekRequest2D).WithSpeed(stationary ? TrekSpeed.Stationary : TrekSpeed.Fast));
            Assert.Equal(waypoint - origin, steering.PreparedHeading);
            Assert.Equal(host.Motor!.PreparedTravelHeading, steering.PreparedHeading);
            Assert.Equal(expected, proposal);
            Assert.Equal(host.Request.Target.Center, proposal);
            Assert.Equal(origin, steering.Pose.Center);
            Assert.Equal(host.GuidanceStatus, steering.GuidanceStatus);

            var accepted = reject ? origin : proposal;
            steering.LateSimulate(At(accepted));
            host.Accept(accepted);
            host.LateSimulate();
            context.LateSimulate();
            Assert.Equal(accepted, steering.Pose.Center);
            Assert.Equal(host.Pose, steering.Pose);
            Assert.Equal(NavigationGuideStatus.Success, steering.GuidanceStatus);
            Assert.Equal(host.GuidanceStatus, steering.GuidanceStatus);
            Assert.Equal(accepted == end, steering.HasArrived);
            Assert.Equal(host.HasArrived, steering.HasArrived);
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void RejectedReplacementKeepsTheAcceptedLegAndGroup(PathAlgorithm algorithm)
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, default, Fixed64.Quarter);
        using var direct = new NavSteering2D(context, "plane", Guid.Parse("e64083b2-262b-40e8-938d-a0d9bcc04fda"),
            At(default), host.NavigationProfile);
        Assert.Equal(NavigationGuideStatus.Success, host.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, algorithm, Budget, 7));
        Assert.Equal(NavigationGuideStatus.Success, direct.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, algorithm, Budget, 7));
        Step(default);
        Step(Vector2d.Right * Fixed64.Quarter);
        var invalid = Cell(1000, 0);
        Assert.Equal(NavigationGuideStatus.InvalidEnd, host.ApplyGuidedTrekRequest(invalid, Policy.Key, algorithm, Budget, 8));
        Assert.Equal(NavigationGuideStatus.InvalidEnd, direct.ApplyGuidedTrekRequest(invalid, Policy.Key, algorithm, Budget, 8));
        Assert.Equal(7, direct.MovementGroupId);
        Assert.Equal(7, host.MovementGroupId);
        Assert.Equal(NavigationGuideStatus.Success, direct.GuidanceStatus);
        Assert.Equal(direct.GuidanceStatus, host.GuidanceStatus);
        Assert.Equal(Fixed64.One, direct.GuideCost);
        Assert.Equal(direct.GuideCost, host.GuideCost);
        for (int i = 2; i <= 4; i++)
            Step(Vector2d.Right * (Fixed64.Quarter * i));
        Assert.True(host.HasArrived && direct.HasArrived);

        static NavigationMotionResult2D At(Vector2d center) =>
            new(new NavigationPose2D(center, default), NavigationSupportStatus.NotApplicable);

        void Step(Vector2d expected)
        {
            context.Simulate();
            Assert.Equal(expected, direct.Simulate(Fixed64.Quarter));
            host.Simulate();
            Assert.Equal(expected, host.Request.Target.Center);
            direct.LateSimulate(At(expected));
            host.Accept(expected);
            host.LateSimulate();
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void TopDownPreviewRetiresOnlyAfterOnSegmentProgress(PathAlgorithm algorithm)
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, default, Fixed64.Quarter);
        using var direct = new NavSteering2D(context, "plane", Guid.Parse("e64083b2-262b-40e8-938d-a0d9bcc04fda"),
            At(default), host.NavigationProfile);
        host.ConfigurePathRechecks(1, 0);
        direct.ConfigurePathRechecks(1, 0);
        Assert.Equal(NavigationGuideStatus.Success, host.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, algorithm, Budget));
        Assert.Equal(NavigationGuideStatus.Success, direct.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, algorithm, Budget));
        int changes = 0;
        host.CommittedCellChanged += _ => changes++;
        var quarter = Vector2d.Right * Fixed64.Quarter;
        var offset = Vector2d.Forward * Fixed64.Eighth;

        Step(quarter, offset, NavigationStepOutcome.Deflected);
        Step(default, default, NavigationStepOutcome.Accepted);
        Step(quarter, quarter * Fixed64.Half, NavigationStepOutcome.Clipped);

        // The preview retired the starting anchor. Abort must retain this progress and the last outcome.
        context.Simulate();
        var retry = direct.Simulate(Fixed64.Quarter);
        host.Simulate();
        Assert.Equal(quarter + quarter * Fixed64.Half, retry);
        Assert.Equal(retry, host.Request.Target.Center);
        direct.AbortStep();
        host.AbortFrameMotion();
        context.LateSimulate();
        Assert.Equal(NavigationStepOutcome.Clipped, direct.LastStepOutcome);
        Assert.Equal(direct.LastStepOutcome, host.LastStepOutcome);
        Assert.Equal(1, changes);

        Step(retry, quarter * Fixed64.Half, NavigationStepOutcome.Blocked);
        Step(retry, retry, NavigationStepOutcome.Accepted);
        Step(retry + quarter, retry + quarter, NavigationStepOutcome.Accepted);
        Step(retry + quarter * Fixed64.Two, retry + quarter * Fixed64.Two, NavigationStepOutcome.Accepted);
        Step(Vector2d.Right, Vector2d.Right, NavigationStepOutcome.Accepted);
        Assert.True(direct.HasArrived);
        Assert.True(host.HasArrived);
        Assert.Equal(2, changes);

        static NavigationMotionResult2D At(Vector2d point) =>
            new(new NavigationPose2D(point, default), NavigationSupportStatus.NotApplicable);

        void Step(Vector2d expected, Vector2d accepted, NavigationStepOutcome outcome)
        {
            context.Simulate();
            Assert.Equal(expected, direct.Simulate(Fixed64.Quarter));
            host.Simulate();
            Assert.Equal(expected, host.Request.Target.Center);
            Assert.Equal(direct.PreparedHeading, host.Steering!.PreparedHeading);
            direct.LateSimulate(At(accepted));
            host.Accept(accepted);
            host.LateSimulate();
            context.LateSimulate();
            Assert.Equal(outcome, host.LastStepOutcome);
            Assert.Equal(outcome, direct.LastStepOutcome);
            Assert.Equal(accepted, direct.Pose.Center);
            Assert.Equal(accepted, host.Pose.Center);
            Assert.Equal(NavigationGuideStatus.Success, direct.GuidanceStatus);
            Assert.Equal(host.GuidanceStatus, direct.GuidanceStatus);
        }
    }

    [Fact]
    public void OnePlanarActorCannotOwnTwoSteeringSessionsInTheSameWorld()
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, default, Fixed64.Quarter);
        var initial = new NavigationMotionResult2D(host.Pose, NavigationSupportStatus.NotApplicable);
        var id = host.GlobalId;
        var profile = host.NavigationProfile;
        Assert.Throws<InvalidOperationException>(() => new NavSteering2D(context, "plane", id, initial, profile));
        host.Dispose();
        using var standalone = new NavSteering2D(context, "plane", id, initial, profile);
        Assert.Throws<InvalidOperationException>(() => new Host(context, default, profile.Radius));
        standalone.Dispose();
        using var rebound = new Host(context, default, profile.Radius);
        Assert.Equal(id, rebound.Steering!.GlobalId);
    }

    [Fact]
    public void StandaloneSteeringRejectsInvalidBindingsAndInstalledCommands()
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, default, Fixed64.Quarter);
        var installed = host.Steering!;
        var initial = new NavigationMotionResult2D(host.Pose, NavigationSupportStatus.NotApplicable);
        Assert.Equal(host.GlobalId, installed.GlobalId);
        Assert.Equal(host.NavigationProfile, installed.NavigationProfile);
        Assert.Throws<ArgumentException>(() => new NavSteering2D(context, "plane", Guid.Empty, initial, host.NavigationProfile));
        Assert.Throws<ArgumentException>(() => new NavSteering2D(context, "absent", host.GlobalId, initial, host.NavigationProfile));
        Assert.Throws<ArgumentException>(() => new NavSteering2D(context, "plane", host.GlobalId, initial,
            host.NavigationProfile, TraversalMedium.Gas));

        Assert.Equal(NavigationGuideStatus.Success, host.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget));
        Assert.Throws<InvalidOperationException>(() => installed.Simulate(Fixed64.One));
        Assert.Throws<InvalidOperationException>(installed.Dispose);
        context.Simulate();
        host.Simulate();
        Assert.True(installed.HasPreparedStep);
        Assert.Throws<InvalidOperationException>(installed.CancelGuidance);
        Assert.Throws<InvalidOperationException>(() => installed.LateSimulate(initial));
        Assert.Throws<InvalidOperationException>(installed.AbortStep);
        host.AbortFrameMotion();
        Assert.False(installed.HasPreparedStep);
        Assert.Equal(NavigationGuideStatus.Success, installed.GuidanceStatus);
        context.LateSimulate();
    }

    [Fact]
    public void StandaloneSteeringAbortAndStaleCommitKeepTheAcceptedOrigin()
    {
        using var context = CreateScene(portal: false);
        var initial = new NavigationMotionResult2D(default, NavigationSupportStatus.NotApplicable);
        var profile = new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Quarter,
            default, default, default, default, TraversalMedia.Solid, TraversalCapability.None);
        using var steering = new NavSteering2D(context, "plane", Guid.Parse("95c55267-c262-411b-9ad0-93482160d35d"),
            initial, profile);
        steering.ConfigurePathRechecks(1, 0);
        Assert.Equal(NavigationGuideStatus.Success,
            steering.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.FlowField, Budget));
        Assert.Throws<ArgumentOutOfRangeException>(() => steering.Simulate(-Fixed64.One));
        Assert.Throws<InvalidOperationException>(() => steering.LateSimulate(initial));

        context.Simulate();
        var step = steering.Simulate(Fixed64.Half);
        Assert.Equal(Vector2d.Right * Fixed64.Half, step);
        Assert.Throws<InvalidOperationException>(() => steering.Simulate(default));
        Assert.Throws<InvalidOperationException>(steering.CancelGuidance);
        steering.AbortStep();
        Assert.False(steering.HasPreparedStep);
        Assert.Equal(Vector2d.Zero, steering.PreparedHeading);
        Assert.Throws<InvalidOperationException>(() => steering.Simulate(Fixed64.One));
        context.LateSimulate();

        context.Simulate();
        Assert.Equal(step, steering.Simulate(Fixed64.Half));
        context.LateSimulate();
        context.Simulate();
        Assert.Throws<InvalidOperationException>(() => steering.LateSimulate(initial));
        steering.AbortStep();
        Assert.Equal(initial.Accepted, steering.Pose);
        Assert.Equal(step, steering.Simulate(Fixed64.Half));
        context.World.Reset();
        Assert.False(steering.HasPreparedStep);
        Assert.Throws<InvalidOperationException>(() => steering.LateSimulate(initial));
        Assert.Null(steering.GuidanceStatus);
        context.LateSimulate();
        context.Reset();
        Assert.Throws<InvalidOperationException>(() => steering.Simulate(Fixed64.One));
        context.World.Dispose();
        Assert.Throws<InvalidOperationException>(steering.CancelGuidance);
        context.Dispose();
        Assert.Throws<ObjectDisposedException>(steering.CancelGuidance);
        steering.Dispose();
        Assert.Throws<ObjectDisposedException>(steering.CancelGuidance);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void ReplacementKeepsOneTicketAndRechecksTheLatestAcceptedOrigin(PathAlgorithm algorithm)
    {
        using var context = CreateScene(false);
        var profile = new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Quarter,
            default, default, default, default, TraversalMedia.Solid, TraversalCapability.None);
        using var steering = new NavSteering2D(context, "plane", Guid.Parse("9771dc1c-74cd-40c5-9808-67f64bb85d09"),
            At(default), profile);
        var cache = context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
        var scheduler = context.Guides.Scheduler;
        steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        Assert.Equal(NavigationGuideStatus.Pending, steering.ApplyGuidedTrekRequest(Cell(0, 1), Policy.Key, algorithm, Budget));
        for (int i = 0; i < 32 && cache.ActiveLeaseCount == 0; i++)
        {
            context.Simulate();
            context.LateSimulate();
        }
        Assert.Equal(1, cache.ActiveLeaseCount);
        Assert.Equal(NavigationGuideStatus.Pending, steering.ApplyGuidedTrekRequest(Cell(4, 0), Policy.Key, algorithm, Budget));
        Assert.Equal(0, cache.ActiveLeaseCount);
        Assert.Equal(1, scheduler.RetainedRequestCount);

        // The host carries the actor twice while the replacement is queued.
        var offset = Vector2d.Forward * Fixed64.Quarter;
        for (int i = 1; i <= 2; i++)
        {
            context.Simulate();
            Assert.Equal(steering.Pose.Center, steering.Simulate(Fixed64.Quarter));
            steering.LateSimulate(At(offset * (Fixed64.Half * i)));
            context.LateSimulate();
        }
        for (int i = 0; i < 128 && scheduler.RetainedValidationInterestCount == 0; i++)
        {
            context.Simulate();
            Assert.Equal(offset, steering.Simulate(Fixed64.Quarter));
            steering.LateSimulate(At(offset));
            context.LateSimulate();
        }
        Assert.Equal(1, scheduler.RetainedValidationInterestCount);
        steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Immediate);
        Assert.Equal(NavigationGuideStatus.InvalidEnd,
            steering.ApplyGuidedTrekRequest(Cell(1000, 0), Policy.Key, algorithm, Budget));
        Assert.Equal(1, scheduler.RetainedValidationInterestCount);
        // A nearby body can influence ordinary movement but cannot bend a connector
        // whose validation turn covered only the route back to the original anchor.
        var peer = new PlanarBody(1, new Vector3d(default, Fixed64.One, -Fixed64.Quarter));
        Assert.True(context.World.TryGetGrid(peer.Position, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(Cell(0, 0).Index, peer));
        steering.BehaviorWeights = new() { Avoidance = Fixed64.One };
        context.Simulate();
        Assert.Equal(Vector2d.Right, steering.ComputeCombinedSteering(-Vector2d.Forward, Fixed64.One));
        Assert.Equal(Vector2d.Forward * Fixed64.Eighth, steering.Simulate(Fixed64.Eighth, -Vector2d.Forward));
        steering.AbortStep();
        context.LateSimulate();
        Assert.Equal(offset, steering.Pose.Center);
        for (int i = 0; i < 128 && !steering.HasArrived; i++)
        {
            context.Simulate();
            var target = steering.Simulate(Fixed64.Quarter);
            if (i == 0)
                Assert.Equal(Vector2d.Zero, target);
            steering.LateSimulate(At(target));
            context.LateSimulate();
        }
        Assert.True(steering.HasArrived);
        Assert.Equal(Vector2d.Right * (Fixed64)4, steering.Pose.Center);
        Assert.Equal(0, scheduler.RetainedRequestCount);
        Assert.Equal(0, scheduler.RetainedValidationInterestCount);
        Assert.Equal(0, cache.ActiveLeaseCount);

        static NavigationMotionResult2D At(Vector2d center) =>
            new(new NavigationPose2D(center, default), NavigationSupportStatus.NotApplicable);
    }

    [Fact]
    public void StandaloneSteeringCancelReleasesScheduledWorkAndGroupMembership()
    {
        using var context = CreateScene(portal: false);
        var profile = new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Quarter,
            default, default, default, default, TraversalMedia.Solid, TraversalCapability.None);
        var initial = new NavigationMotionResult2D(default, NavigationSupportStatus.NotApplicable);
        using var steering = new NavSteering2D(context, "plane", Guid.Parse("daca9863-d889-4a23-923e-283e0d9788a4"),
            initial, profile);
        steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        Assert.Equal(NavigationGuideStatus.Pending, steering.ApplyGuidedTrekRequest(
            Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget, groupId: 7));
        Assert.Equal(7, steering.MovementGroupId);
        steering.CancelGuidance();
        Assert.Equal(-1, steering.MovementGroupId);
        context.Simulate();
        Assert.Equal(initial.Accepted.Center, steering.Simulate(Fixed64.One));
        steering.LateSimulate(initial);
        context.LateSimulate();
        Assert.Null(steering.GuidanceStatus);
        Assert.False(steering.HasArrived);
    }
}
