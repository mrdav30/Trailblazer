using System;
using System.Collections.Generic;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Steering;

public sealed class SpatialRecoveryTests
{
    [Theory]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(2, false)]
    public void FlowCanReturnToTheRebasedAnchorWithinOneAttempt(int x, bool open)
    {
        using var context = CreateFlowLane(x, open, out var query);
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestFlowField(query, out var first));
        using var guide = first!.Value;
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestFlowField(query, out var second));
        using var peer = second!.Value;
        var anchor = query.Start.Position + Vector3d.Right * x;
        var push = anchor + Vector3d.Forward * Fixed64.FromFraction(3, 8);
        var budget = new GuideSampleWorkBudget(256, 128, 1, 32, 32, 128, 1);
        var noRecovery = new GuideSampleWorkBudget(256, 128, 1, 32, 32, 128, 0);
        var step = new GuideSampleWorkMeter(budget);
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, guide.CheckStep(push, ref step));
        Assert.Equal(NavigationGuideStatus.BudgetExceeded, guide.TrySample(push, noRecovery, out _));
        Assert.Equal(NavigationGuideStatus.Success, guide.TrySample(query.Start.Position, noRecovery, out _));

        if (!open)
        {
            Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, guide.TrySample(push, budget, out _));
            Assert.Equal(NavigationGuideStatus.Success, guide.TrySample(query.Start.Position, noRecovery, out _));
            return;
        }

        var noRay = new GuideSampleWorkBudget(256, 128, 1, 32, 32, 0, 1);
        Assert.Equal(NavigationGuideStatus.BudgetExceeded, guide.TrySample(push, noRay, out _));
        Assert.Equal(NavigationGuideStatus.Success, guide.TrySample(query.Start.Position, noRecovery, out _));
        // Repeated physical pushes can revisit more sources than the field has cells.
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(NavigationGuideStatus.Success, guide.TrySample(push, budget, out var recovery));
            Assert.True(recovery.IsRejoining);
            Assert.Equal(anchor, recovery.Target);
            Assert.Equal(-Vector3d.Forward, recovery.Heading);
            Assert.Equal(NavigationGuideStatus.Success, peer.TrySample(query.Start.Position, noRecovery, out _));
            Assert.Equal(NavigationGuideStatus.Success, guide.TrySample(anchor, noRecovery, out var next));
            Assert.Equal(x == 3 ? Vector3d.Zero : Vector3d.Right, next.Heading);
            Assert.Equal(NavigationGuideStatus.Success, guide.TrySample(query.Start.Position, budget, out _));
        }
    }

    internal static TrailblazerWorldContext CreateFlowLane(int x, bool open, out PathQuery query)
    {
        var context = PathTestFactory.CreateContextWithGrid();
        Assert.True(context.World.TryGetGrid(Vector3d.Zero, out var grid));
        var map = new NavigationMapBuilder("lane", grid!.Configuration);
        var floor = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        for (int i = 0; i <= 3; i++)
            map.AddCell(new VoxelIndex(i + 4, 4, 4), floor);
        if (open)
            map.AddCell(new VoxelIndex(x + 4, 4, 5), floor);
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1),
            [new NavigationAreaRule(true, Fixed64.Zero)]);
        GuidedPathTestScene.PublishMapAndPolicy(context, map.Build(), 1, OverlayReplacementPolicy.Clear, 1, policy, 2);
        context.LateSimulate();
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.One, Fixed64.Half),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        var start = Vector3d.Down * Fixed64.Half;
        query = new PathQuery(new NavigationEndpoint(start, "lane"), new NavigationEndpoint(start + Vector3d.Right * 3, "lane"),
            profile, policy.Key, new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), PathAlgorithm.FlowField,
            new NavigationWorkBudget(65536, 256, 256, 4096, 4096, 0, 0, 0, 1024, 4096, 0), false,
            arrivalRadius: Fixed64.Eighth);
        return context;
    }

    [Theory]
    [InlineData(NavigationAcquisitionMode.Immediate, 1)]
    [InlineData(NavigationAcquisitionMode.Scheduled, -1)]
    [InlineData(NavigationAcquisitionMode.Immediate, 1, true)]
    [InlineData(NavigationAcquisitionMode.Scheduled, 1, false, true)]
    [InlineData(NavigationAcquisitionMode.Scheduled, 1, false, false, true)]
    public void DisplacedWalkerRejoinsTheSameSimplifiedLegBesideAGatepost(
        NavigationAcquisitionMode mode, int side, bool blockReturn = false, bool tight = false, bool far = false)
    {
        using var context = PathTestFactory.CreateContextWithGrid(new Vector3d(-1, -1, -1), new Vector3d(22, 3, 12));
        context.SetFrameRate(32);
        Assert.True(context.World.TryGetGrid(Vector3d.Zero, out var grid));
        var map = new NavigationMapBuilder("gate", grid!.Configuration);
        var floor = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        for (int x = 5; x <= 16; x++)
            for (int z = 4; z <= 6; z++)
                if (x != 10 || z == 5)
                    map.AddCell(new VoxelIndex(x + 1, 1, z + 1), floor);
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        GuidedPathTestScene.PublishMapAndPolicy(context, map.Build(), 1, OverlayReplacementPolicy.Clear, 1, policy, 2);
        context.LateSimulate();

        var radius = tight ? Fixed64.Half - Fixed64.FromRaw(32) : Fixed64.FromFraction(3, 8);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(radius, Fixed64.One, Fixed64.Half),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        var root = new Vector3d(5, 0, 5);
        var start = root - Vector3d.Up * Fixed64.Half;
        var goal = start + Vector3d.Right * 11;
        // Keep the guide even when a direct shortcut would be available.
        var query = new PathQuery(new NavigationEndpoint(start, "gate"), new NavigationEndpoint(goal, "gate"),
            profile, policy.Key, new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), PathAlgorithm.AStar,
            new NavigationWorkBudget(65536, 256, 256, 4096, 4096, 0, 0, 0, 1024, 4096, 64),
            allowTransitions: false, arrivalRadius: Fixed64.Eighth);
        var actor = new TestNavigator(context);
        try
        {
            actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, root, profile,
                modules: NavigatorModules.Steering);
            var steering = actor.Steering!;
            steering.BrakingPower = (Fixed64)64;
            steering.ConfigureAcquisitionMode(mode);
            actor.ApplyGuidedTrekRequest(query);
            for (int i = 0; i < 32 && !steering.HasNavigationGuidance; i++)
                Step(root);
            Assert.Equal(goal, steering.ApproachTarget);

            // The host can displace the walker. Only a failed sweep triggers the return.
            // In the tight case only 32 raw units fit on each side. Even a
            // correction as small as Epsilon matters when the shoulder enters.
            var center = root + Vector3d.Right * (tight ? Fixed64.FromFraction(4607, 1024) : Fixed64.FromFraction(65, 16));
            // A larger displacement needs a validation turn. Claim it on
            // refusal so the next Scheduled sample can still move.
            var offset = tight ? Fixed64.Epsilon : far ? Fixed64.One : Fixed64.Half;
            var pushed = center + Vector3d.Forward * offset * side;
            Step(pushed);
            Assert.Equal(goal, steering.ApproachTarget);
            Step();
            Assert.Equal(pushed, actor.Position);
            Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, steering.LastMovementStatus);

            if (blockReturn)
            {
                // A second push puts the walker outside the floor. A failed return
                // must not replace the waypoint when the host restores valid support.
                var outside = pushed + Vector3d.Forward;
                Step(outside);
                Assert.Equal(center - Vector3d.Up * Fixed64.Half, steering.ApproachTarget);
                Step(pushed);
                Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, steering.LastMovementStatus);
                Step();
                Assert.Equal(goal, steering.ApproachTarget);
                Assert.Equal(pushed, actor.Position);
            }
            for (int i = 0; i < 12 && actor.Position != center; i++)
            {
                Step();
                Assert.Equal(NavigationGuideStatus.Success, steering.LastMovementStatus);
                Assert.Equal(center - Vector3d.Up * Fixed64.Half, steering.ApproachTarget);
                Assert.Equal(center.X, actor.Position.X);
            }
            Assert.Equal(center, actor.Position);
            Step();
            Assert.Equal(goal, steering.ApproachTarget);
            Assert.Equal(start, steering.CurrentQuery!.Value.Start.Position);
            for (int i = 0; i < 64 && !steering.IsAtDestination; i++)
                Step();
            Assert.True(steering.IsAtDestination);
        }
        finally
        {
            actor.Reset();
        }

        void Step(Vector3d? accepted = null)
        {
            context.Simulate();
            actor.Simulate(Fixed64.Eighth);
            actor.AcceptPosition(accepted ?? actor.RequestedFramePosition);
            context.LateSimulate();
        }
    }

    [Fact]
    public void WalkingProjectionUsesTheAcceptedHeight()
    {
        var start = Vector3d.Zero;
        var end = new Vector3d(2, 0, 2);
        var foot = new Vector3d(2, 1, 0);
        Assert.Equal(new Vector3d(1, 1, 1), TrailblazerGuideService.ProjectOnLeg(foot, start, end));
        Assert.Equal(Vector3d.Up, TrailblazerGuideService.ProjectOnLeg(foot, start, start));
    }

    [Theory]
    [InlineData(NavigationAcquisitionMode.Immediate, null, false)]
    [InlineData(NavigationAcquisitionMode.Immediate, "annex", false)]
    [InlineData(NavigationAcquisitionMode.Scheduled, "unused", false)]
    [InlineData(NavigationAcquisitionMode.Scheduled, "annex", true)]
    [InlineData(NavigationAcquisitionMode.Scheduled, "annex", true, PathAlgorithm.FlowField)]
    [InlineData(NavigationAcquisitionMode.Immediate, "unused", true)]
    [InlineData(NavigationAcquisitionMode.Immediate, "unused", true, PathAlgorithm.FlowField)]
    [InlineData(NavigationAcquisitionMode.Immediate, "unused", true, PathAlgorithm.AStar, false)]
    [InlineData(NavigationAcquisitionMode.Immediate, "unused", true, PathAlgorithm.FlowField, false)]
    public void VisibleGateRemainsPassableWithAnotherGrid(NavigationAcquisitionMode mode, string? otherMap,
        bool overlap, PathAlgorithm algorithm = PathAlgorithm.AStar, bool named = true)
    {
        using var context = PathTestFactory.CreateContextWithGrid(new Vector3d(-1, -1, -1), new Vector3d(22, 3, 12));
        context.SetFrameRate(32);
        Assert.True(context.World.TryGetGrid(Vector3d.Zero, out var grid));
        var map = new NavigationMapBuilder("route", grid!.Configuration);
        var cell = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        for (int x = 8; x <= 10; x++)
            for (int z = 4; z <= 6; z++)
                if (x != 10 || z == 5)
                    map.AddCell(new VoxelIndex(x + 1, 1, z + 1), cell);
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        var route = new NavigationMapCommitOperation(new PreparedNavigationMap(map.Build(), 1),
            OverlayReplacementPolicy.Clear, 2, 1);
        var rules = new NavigationAreaPolicyCommitOperation(policy, 1, 1);
        Assert.True(context.Pathing.Admit(rules));
        Assert.True(context.Pathing.Admit(route));
        if (otherMap != null)
        {
            var other = overlap
                ? new GridConfiguration(new Vector3d(8, -1, -1), new Vector3d(100, 3, 8))
                : new GridConfiguration(new Vector3d(100, -1, -1), new Vector3d(108, 2, 7));
            Assert.True(context.World.TryAddGrid(other, out _));
            var unused = new NavigationMapBuilder(otherMap, other);
            unused.AddCell(new VoxelIndex(1, 1, 1), cell);
            var publish = new NavigationMapCommitOperation(new PreparedNavigationMap(unused.Build(), 1),
                OverlayReplacementPolicy.Clear, 3, context.FrameCount + 1);
            Assert.True(context.Pathing.Admit(publish));
            GuidedPathTestScene.AdvanceUntilApplied(context, route.Receipt, rules.Receipt, publish.Receipt);
        }
        else
            GuidedPathTestScene.AdvanceUntilApplied(context, route.Receipt, rules.Receipt);
        context.LateSimulate();
        Assert.Equal(overlap, context.World.MayHaveOverlappingRegistrations);
        Assert.Equal(otherMap == null ? 1 : 2, context.Pathing.NavigationGraphStore.Current.MapCount);

        var stride = Fixed64.FromFraction(3, 8);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(stride, Fixed64.One, Fixed64.Half),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        var start = new Vector3d(9, 0, 4) - Vector3d.Up * Fixed64.Half;
        var goal = start + Vector3d.Right + Vector3d.Forward;
        var id = named ? "route" : null;
        var query = new PathQuery(new NavigationEndpoint(start, id), new NavigationEndpoint(goal, id),
            profile, policy.Key, new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), algorithm,
            new NavigationWorkBudget(1048576, 1024, 4096, 65536, 65536, 1024, 1024, 1024, 65536, 65536, 0), allowTransitions: false);
        var actor = new TestNavigator(context);
        try
        {
            actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, new Vector3d(9, 0, 4), profile,
                modules: NavigatorModules.Steering);
            var steering = actor.Steering!;
            steering.ConfigureAcquisitionMode(mode);
            steering.ConfigurePathRechecks(64);
            steering.WaypointTolerance = Fixed64.Zero;
            actor.ApplyGuidedTrekRequest(query);
            for (int frame = 0; frame < 32 && !steering.IsAtDestination; frame++)
            {
                context.Simulate();
                actor.Simulate(stride);
                if (actor.FootPosition == start + Vector3d.Forward * stride)
                    Assert.Equal(NavigationGuideStatus.Success, steering.LastMovementStatus);
                actor.AcceptPosition(actor.RequestedFramePosition);
                context.LateSimulate();
            }
            Assert.True(steering.IsAtDestination);
            Assert.Equal(goal, actor.FootPosition);
        }
        finally
        {
            actor.Reset();
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate, true)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled, true)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate, true)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled, true)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate, true, true)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled, true, true)]
    public void DodgeBesideAGatepostRecoversBeforeTheNextVisibilitySlot(
        PathAlgorithm algorithm, NavigationAcquisitionMode mode, bool throughGate = false, bool defaultTolerance = false)
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        context.SetFrameRate(32);
        context.Forces.GravityForce = Fixed64.Zero;
        Assert.True(context.World.TryGetGrid(Vector3d.Zero, out var grid));
        Assert.True(grid!.Configuration.TryNormalize(out var binding));
        var map = new NavigationMapBuilder("gate", binding);
        // The open cell on the left ends halfway along the direct leg.
        for (int x = 3; x <= 5; x++)
            for (int z = 3; z <= 5; z++)
                if (x != 3 || z == 4)
                    map.AddCell(new VoxelIndex(x, 4, z), GuidedPathTestScene.Cell(TraversalMedia.Solid));
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        GuidedPathTestScene.PublishMapAndPolicy(context, map.Build(), 1, OverlayReplacementPolicy.Clear, 1, policy, 2);
        context.LateSimulate();

        var radius = Fixed64.FromFraction(3, 8);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(radius, Fixed64.One, Fixed64.Half),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        var center = GuidedPathTestScene.Anchor(binding, new VoxelIndex(4, 4, 4));
        var start = throughGate ? center + Vector3d.Forward : center;
        var goal = throughGate ? center - Vector3d.Right : center - Vector3d.Forward;
        var parked = center + (throughGate
            ? new Vector3d(radius * 2, default, -radius * 2)
            : new Vector3d(radius, default, radius * 2));
        var query = new PathQuery(new NavigationEndpoint(start, "gate"), new NavigationEndpoint(goal, "gate"),
            profile, policy.Key, new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), algorithm,
            new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 128, 1024, 0), allowTransitions: false);
        var actor = new TestNavigator(context);
        var peer = new TestNavigator(context);
        try
        {
            Activate(actor, 1, start);
            Activate(peer, 2, parked);
            var steering = actor.Steering!;
            steering.ConfigureAcquisitionMode(mode);
            steering.ConfigurePathRechecks(64);
            if (!defaultTolerance)
                steering.WaypointTolerance = Fixed64.Zero;
            steering.BrakingPower = (Fixed64)64;
            steering.BehaviorWeights = new() { Avoidance = throughGate ? Fixed64.Two : Fixed64.One };
            actor.ApplyGuidedTrekRequest(query, TrekSpeed.Fast);
            int holds = 0;
            for (int frame = 0; frame < 40 && !steering.IsAtDestination; frame++)
            {
                context.Simulate();
                actor.Simulate();
                peer.Simulate();
                if (steering.LastMovementStatus == NavigationGuideStatus.LocalRecoveryRequired)
                {
                    Assert.Equal(actor.Position, actor.RequestedFramePosition);
                    holds++;
                }
                actor.LateSimulate();
                peer.LateSimulate();
                context.LateSimulate();
            }
            Assert.InRange(holds, 0, 1);
            Assert.True(steering.IsAtDestination);
            Assert.Equal(goal, actor.FootPosition);
        }
        finally
        {
            actor.Reset();
            peer.Reset();
        }

        void Activate(TestNavigator walker, int id, Vector3d foot)
        {
            walker.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, foot + Vector3d.Up * Fixed64.Half,
                profile, FixedQuaternion.FromDirection(Vector3d.Right), globalId: new Guid(id, 0, 0, new byte[8]),
                modules: NavigatorModules.Steering | NavigatorModules.Motor);
            walker.ConstrainTestMotionToSurface(start.Y);
            var move = walker.Motor!.Handler.Move;
            move.MaxGroundAcceleration = (Fixed64)1024;
            move.MaxSidewaysSpeed = move.MaxBackwardsSpeed = (Fixed64)(throughGate ? 12 : 4);
            move.Speeds = TrekSpeeds.FromMaximum(move.MaxBackwardsSpeed);
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void SpatialFormationRecordRequiresAnActiveExactGroupTrek(bool memoryPack)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var route, neutral: true);
        var actor = new TestNavigator(context);
        actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, route.Start.Position, route.Agent,
            modules: NavigatorModules.Steering);
        try
        {
            var idle = SerializationUtility.SetPayloadValue(WithOffset(), memoryPack, 9, "Steering", "MovementGroupId");
            actor.ApplyGuidedTrekRequest(route);
            var solo = WithOffset();
            actor.ApplyGuidedTrekRequest(route, groupId: 9);
            var regional = SerializationUtility.SetPayloadValue(WithOffset(), memoryPack, Fixed64.One,
                "PathSession", "ArrivalRadius");
            Step();
            var position = actor.Position;
            Assert.Equal(route.Start.Position + Vector3d.Right * Fixed64.Quarter, position);
            foreach (var payload in new[] { idle, solo, regional })
            {
                Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(actor, payload, memoryPack));
                Assert.Equal(position, actor.Position);
                Assert.Equal(9, actor.Steering!.MovementGroupID);
                Assert.True(actor.Steering.HasLineOfSightPath);
            }
            Step();
            Assert.Equal(position + Vector3d.Right * Fixed64.Quarter, actor.Position);
        }
        finally
        {
            actor.Reset();
        }

        object WithOffset() => SerializationUtility.SetPayloadValue<Vector3d?>(
            SerializationUtility.SerializeRecord(actor, memoryPack), memoryPack, Vector3d.Left, "Steering", "FormationOffset");

        void Step()
        {
            context.Simulate();
            actor.Simulate(Fixed64.Quarter);
            actor.AcceptPosition(actor.RequestedFramePosition);
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled)]
    public void DirectOrderRechecksEveryStepAcrossOpenFaces(PathAlgorithm algorithm, NavigationAcquisitionMode mode)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(algorithm, out var lane, neutral: true);
        var start = lane.Start.Position + Vector3d.Right * Fixed64.FromFraction(3, 4);
        var shape = new KinematicBodyShape(Fixed64.FromFraction(3, 8), Fixed64.One, Fixed64.Zero);
        var profile = new NavigationAgentProfile(shape, default, default, TraversalMedia.Solid, TraversalCapability.None);
        var actor = new TestNavigator(context);
        actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, start, profile, modules: NavigatorModules.Steering);
        try
        {
            var steering = actor.Steering!;
            steering.ConfigureAcquisitionMode(mode);
            steering.ConfigurePathRechecks(1);
            steering.WaypointTolerance = Fixed64.Zero;
            actor.ApplyGuidedTrekRequest(new PathQuery(new NavigationEndpoint(start, "acquisition"), lane.End,
                profile, lane.AreaPolicy, lane.Traversal, algorithm, lane.Budget, allowTransitions: false));
            for (int frame = 0; frame < 32 && !steering.IsAtDestination; frame++)
            {
                context.Simulate();
                actor.Simulate(Fixed64.Eighth);
                if (!steering.IsAwaitingGuidance && !steering.IsAtDestination)
                {
                    Assert.True(steering.HasLineOfSightPath);
                    Assert.Equal(actor.Position + Vector3d.Right * Fixed64.Eighth, actor.RequestedFramePosition);
                }
                actor.AcceptPosition(actor.RequestedFramePosition);
                context.LateSimulate();
            }
            Assert.True(steering.IsAtDestination);
            Assert.Equal(lane.End.Position, actor.Position);
        }
        finally
        {
            actor.Reset();
        }
    }

    [Fact]
    public void ChangingIdleProfilesCannotCreateFormationIntent()
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var lane, neutral: true);
        var first = new TestNavigator(context);
        var second = new TestNavigator(context);
        try
        {
            Replace(first, 1, lane.Start.Position);
            Replace(second, 2, lane.Start.Position + Vector3d.Right);
            var saved = SerializationUtility.SerializeRecord(first, false);
            SerializationUtility.PopulateRecord(first, saved, false);
            Assert.Equal(7, first.Steering!.MovementGroupID);
            Assert.Null(first.Steering.CurrentQuery);
            Assert.False(first.Steering.ShouldMove);
        }
        finally
        {
            first.Reset();
            second.Reset();
        }

        void Replace(TestNavigator actor, int id, Vector3d foot)
        {
            actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, foot, lane.Agent,
                globalId: new Guid(id, 0, 0, new byte[8]), modules: NavigatorModules.Steering);
            actor.Steering!.AddToMovementGroup(7);
            var shape = new KinematicBodyShape(default, Fixed64.One, Fixed64.Half);
            var profile = new NavigationAgentProfile(shape, default, default, TraversalMedia.Solid, TraversalCapability.None);
            Assert.Equal(NavigationProfileReplacementStatus.Applied, actor.TryReplaceNavigationProfile(profile));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void APushOffTheLaneRetiresOnlyADirectLeg(bool canPathfind, bool guided)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var route, neutral: !guided);
        var actor = new TestNavigator(context);
        actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, route.Start.Position, route.Agent,
            modules: NavigatorModules.Steering);
        try
        {
            actor.Steering!.CanPathfind = canPathfind;
            actor.Steering.ConfigurePathRechecks(64, phase: 0);
            actor.ApplyGuidedTrekRequest(route);
            var start = actor.Position;
            var offLane = start + Vector3d.Forward;
            Assert.Equal(start + Vector3d.Right * Fixed64.Quarter, Step(offLane));
            Assert.Equal(NavigationStepOutcome.Deflected, actor.LastStepOutcome);
            var corrected = start + Vector3d.Right;
            Assert.Equal(offLane, Step(corrected));
            Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, actor.Steering.LastMovementStatus);
            Assert.False(actor.Steering.HasLineOfSightPath);
            var next = corrected + Vector3d.Right * Fixed64.Quarter;
            Assert.Equal(next, Step(next));
            Assert.Equal(!guided, actor.Steering.HasLineOfSightPath);
            Assert.Equal(guided, actor.Steering.HasNavigationGuidance);
            Assert.Equal(guided ? start : corrected, actor.Steering.CurrentQuery!.Value.Start.Position);
        }
        finally
        {
            actor.Reset();
        }

        Vector3d Step(Vector3d accepted)
        {
            context.Simulate();
            actor.Simulate(Fixed64.Quarter);
            var proposal = actor.RequestedFramePosition;
            actor.AcceptPosition(accepted);
            context.LateSimulate();
            Assert.Equal(accepted, actor.Position);
            Assert.False(actor.Steering!.IsAtDestination);
            return proposal;
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void StationaryCommitsDisableNavigatorSpeedRecoveryWithoutCancellingTheRoute(PathAlgorithm algorithm)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(algorithm, out var route, neutral: true);
        context.SetFrameRate(8);
        var actor = new TestNavigator(context);
        actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, route.Start.Position, route.Agent,
            modules: NavigatorModules.Steering);
        try
        {
            var steering = actor.Steering!;
            steering.CanPathfind = false;
            var events = "";
            steering.Events.OnIsStuck += () => events += "stuck";
            steering.Events.OnStopMove += () => events += "stop";
            steering.Events.OnArrive += () => events += "arrive";
            actor.ApplyGuidedTrekRequest(route);
            Step(blocked: false);
            var wall = actor.Position;
            Step(blocked: true);
            Assert.True(actor.StuckThresholdSpeed > Fixed64.Zero);
            // At 8 Hz a fixed positive threshold would stop after 2 slow samples,
            // 4 retries and a final check. A stationary Navigator instead measures zero.
            for (int i = 0; i < 8; i++)
            {
                Step(blocked: true);
                Assert.Equal(Fixed64.Zero, actor.StuckThresholdSpeed);
                Assert.Equal(wall, actor.Position);
                Assert.True(steering.ShouldMove);
                Assert.False(steering.IsStuck);
                Assert.False(steering.IsAtDestination);
            }
            Step(blocked: false);
            Assert.Equal(wall + Vector3d.Right * Fixed64.Quarter, actor.Position);
            Assert.Empty(events);
        }
        finally
        {
            actor.Reset();
        }

        void Step(bool blocked)
        {
            context.Simulate();
            actor.Simulate(Fixed64.Quarter);
            Assert.Equal(actor.Position + Vector3d.Right * Fixed64.Quarter, actor.RequestedFramePosition);
            actor.AcceptPosition(blocked ? actor.Position : actor.RequestedFramePosition);
            Assert.Equal(blocked ? NavigationStepOutcome.Blocked : NavigationStepOutcome.Accepted, actor.LastStepOutcome);
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RestoredFormationReprovesTheDirectLegFromAcrossAnOpenCellFace(bool memoryPack)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var lane, neutral: true);
        context.SetFrameRate(32);
        var shape = new KinematicBodyShape(Fixed64.FromFraction(3, 8), Fixed64.One, Fixed64.Zero);
        var profile = new NavigationAgentProfile(shape, default, default, TraversalMedia.Solid, TraversalCapability.None);
        var start = lane.Start.Position;
        var goal = start + Vector3d.Right * Fixed64.Two;
        var target = goal - Vector3d.Right * Fixed64.FromFraction(7, 16);
        var actor = Join(1, start);
        var peer = Join(2, start + Vector3d.Right * Fixed64.FromFraction(7, 8));
        try
        {
            actor.PrewarmMovementGroup();
            peer.PrewarmMovementGroup();
            for (int frame = 1; frame <= 10; frame++)
            {
                context.Simulate();
                actor.Simulate(Fixed64.Eighth);
                peer.Simulate(Fixed64.Eighth);
                actor.AcceptPosition(frame <= 4 ? actor.Position : actor.RequestedFramePosition);
                peer.AcceptPosition(peer.RequestedFramePosition);
                context.LateSimulate();
            }

            // At X 3/4 the foot is in cell 1 but the body still overlaps cell 0.
            Assert.Equal(start + Vector3d.Right * Fixed64.FromFraction(3, 4), actor.Position);
            Assert.Equal(target, actor.Steering!.ApproachTarget);
            Assert.True(peer.Steering!.IsAtDestination);
            var checkpoint = SerializationUtility.SerializeRecord(actor, memoryPack);
            var uninterrupted = Finish();
            Assert.Equal(8, uninterrupted.Count);
            Assert.Equal(target, actor.Position);
            SerializationUtility.PopulateRecord(actor, checkpoint, memoryPack);
            actor.PrewarmMovementGroup();
            Assert.False(actor.Steering.HasLineOfSightPath);
            Assert.Equal(uninterrupted, Finish());
        }
        finally
        {
            actor.Reset();
            peer.Reset();
        }

        TestNavigator Join(int id, Vector3d foot)
        {
            var member = new TestNavigator(context);
            member.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, foot, profile,
                globalId: new Guid(id, 0, 0, new byte[8]), modules: NavigatorModules.Steering);
            member.Steering!.ConfigurePathRechecks(64);
            member.Steering.WaypointTolerance = Fixed64.Zero;
            member.Steering.BehaviorWeights = default;
            var query = new PathQuery(new NavigationEndpoint(foot, "acquisition"),
                new NavigationEndpoint(goal, "acquisition"), profile, lane.AreaPolicy,
                lane.Traversal, PathAlgorithm.AStar, lane.Budget, allowTransitions: false);
            member.ApplyGuidedTrekRequest(query, groupId: 9);
            return member;
        }

        List<Vector3d> Finish()
        {
            var trace = new List<Vector3d>();
            for (int i = 0; i < 16 && actor.Steering!.ShouldMove; i++)
            {
                context.Simulate();
                actor.Simulate(Fixed64.Eighth);
                actor.AcceptPosition(actor.RequestedFramePosition);
                context.LateSimulate();
                trace.Add(actor.Position);
            }
            Assert.True(actor.Steering!.IsAtDestination);
            return trace;
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, false)]
    [InlineData(true, true)]
#endif
    public void SpatialFormationReplaysAfterOnlyOneMemberCanMove(bool memoryPack, bool peerArrived)
    {
        var uninterrupted = Run(false);
        Assert.Equal(Fixed64.FromFraction(11, 8), uninterrupted[^1].Left.X);
        Assert.Equal(Fixed64.FromFraction(21, 8), uninterrupted[^1].Right.X);
        Assert.Equal(uninterrupted, Run(true));
        if (peerArrived)
            Assert.Equal(Fixed64.Two, Run(true, closeOffset: true)[^1].Right.X);

        List<(Vector3d Left, Vector3d Right, bool LeftDone, bool RightDone)> Run(bool restore, bool closeOffset = false)
        {
            using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var route, neutral: true);
            var goal = route.Start.Position + Vector3d.Right * Fixed64.Two;
            var left = Join(1, route.Start.Position);
            var right = Join(2, route.Start.Position + Vector3d.Right * Fixed64.FromFraction(5, 4));
            var trace = new List<(Vector3d, Vector3d, bool, bool)>();
            try
            {
                Frame(blockRight: true);
                Assert.Equal(Fixed64.Quarter, left.Position.X);
                Assert.Equal(NavigationStepOutcome.Blocked, right.LastStepOutcome);
                // The gap shrank from 5/4 to one. Re-centering now would replace
                // the promised 5/8 offsets by 1/2 even after a stable prewarm.
                if (peerArrived)
                {
                    // A finished peer has left the group. The survivor still has a selected leg.
                    for (int i = 0; i < 8 && left.Steering!.ShouldMove; i++)
                        Frame(blockRight: true);
                    Assert.True(left.Steering!.IsAtDestination);
                    Assert.Equal(goal + Vector3d.Right * Fixed64.FromFraction(5, 8), right.Steering!.ApproachTarget);
                }
                if (restore)
                {
                    var first = SerializationUtility.SerializeRecord(left, memoryPack);
                    var second = SerializationUtility.SerializeRecord(right, memoryPack);
                    left.Steering!.StopMove();
                    right.Steering!.StopMove();
                    if (closeOffset)
                    {
                        // Only the chosen endpoint lies in cell 3. The common goal in cell 2 remains legal.
                        var delta = new NavigationMapOverlayDelta("acquisition", cells: new[]
                            { NavigationCellOverlayOperation.Suppress(new VoxelIndex(3, 0, 0)) });
                        var change = new NavigationOverlayCommitOperation(new PreparedNavigationOverlay(
                            new NavigationOverlayTransaction(new[] { delta })), 3, context.FrameCount + 1);
                        Assert.True(context.Pathing.Admit(change));
                        GuidedPathTestScene.AdvanceUntilApplied(context, change.Receipt);
                    }
                    SerializationUtility.PopulateRecord(left, first, memoryPack);
                    SerializationUtility.PopulateRecord(right, second, memoryPack);
                    left.PrewarmMovementGroup();
                    right.PrewarmMovementGroup();
                    Assert.False(right.Steering.HasLineOfSightPath);
                    Assert.Null(right.Steering.ApproachTarget);
                }
                Assert.Equal(peerArrived ? -1 : 9, left.Steering!.MovementGroupID);
                Assert.Equal(9, right.Steering!.MovementGroupID);
                Assert.Equal(goal, right.Steering.CurrentQuery!.Value.End.Position);
                for (int i = 0; i < 16 && (left.Steering.ShouldMove || right.Steering.ShouldMove); i++)
                    Frame(blockRight: false);
                Assert.True(left.Steering.IsAtDestination && right.Steering.IsAtDestination);
                return trace;
            }
            finally
            {
                left.Reset();
                right.Reset();
            }

            TestNavigator Join(int id, Vector3d position)
            {
                var actor = new TestNavigator(context);
                actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, position, route.Agent,
                    globalId: new Guid(id, 0, 0, new byte[8]), modules: NavigatorModules.Steering);
                actor.Steering!.ConfigurePathRechecks(64);
                actor.Steering.WaypointTolerance = Fixed64.Zero;
                var query = new PathQuery(new NavigationEndpoint(position, "acquisition"),
                    new NavigationEndpoint(goal, "acquisition"), route.Agent, route.AreaPolicy,
                    route.Traversal, PathAlgorithm.AStar, route.Budget, allowTransitions: false);
                actor.ApplyGuidedTrekRequest(query, groupId: 9);
                return actor;
            }

            void Frame(bool blockRight)
            {
                context.Simulate();
                left.Simulate(Fixed64.Quarter);
                right.Simulate(Fixed64.Quarter);
                left.AcceptPosition(left.RequestedFramePosition);
                right.AcceptPosition(blockRight ? right.Position : right.RequestedFramePosition);
                context.LateSimulate();
                trace.Add((left.Position, right.Position, left.Steering!.IsAtDestination, right.Steering!.IsAtDestination));
            }
        }
    }
}
