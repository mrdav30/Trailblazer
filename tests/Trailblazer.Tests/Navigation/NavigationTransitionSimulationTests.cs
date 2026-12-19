using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Spatial;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

[Collection("PathingCollection")]
public sealed partial class NavigationTransitionSimulationTests
{
    private const string MapId = "phase7-ladder";

    private static readonly NavigationAreaPolicy Policy = new(
        new NavigationAreaPolicyKey("phase7-simulation", 1),
        new[] { new NavigationAreaRule(true, Fixed64.Zero) });

    private static readonly NavigationWorkBudget Budget = new(
        8_192,
        64,
        1_024,
        8_192,
        1_024,
        1_024,
        1_024,
        64,
        1_024,
        1_024,
        1_024);

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void TakeoffRequiresCommittedFootAndFreshPermission(PathAlgorithm algorithm)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var navigator = StartTakeoff(context, algorithm);
        var action = navigator.PendingTransition!.Value;
        var steering = navigator.Steering!;
        var fly = navigator.Motor!.Handler.Fly!;
        var landing = action.DestinationPosition + Vector3d.Up * navigator.NavigationProfile.Shape.RootToFootOffsetY;

        // The root occupies the destination voxel before the foot reaches the action target.
        navigator.SetAirborne();
        navigator.ResolveAcceptedFramePosition(landing - Vector3d.Up * Fixed64.Quarter);
        navigator.CommitFrameMotion();
        context.LateSimulate();
        var clipped = navigator.LastCommittedCell!.Value;
        clipped.Address.Should().Be(action.DestinationAddress);
        clipped.Medium.Should().Be(TraversalMedium.Gas);
        GridOccupantManager.GetOccupiedIndices(context.World, navigator).Should().ContainSingle();
        Reject();
        navigator.LastCommittedCell.Should().Be(clipped);

        context.Simulate();
        navigator.Simulate();
        navigator.ResolveAcceptedFramePosition(landing);
        navigator.SetGroundContact(action.DestinationPosition.Y, Vector3d.Up);
        navigator.CommitFrameMotion();
        context.LateSimulate();
        navigator.FootPosition.Should().Be(action.DestinationPosition);
        Reject();
        navigator.SetAirborne();
        Reject();

        context.Simulate();
        navigator.Simulate();
        navigator.ResolveAcceptedFramePosition(landing);
        Reject();
        navigator.CommitFrameMotion();
        context.LateSimulate();
        // Even a certified landing cannot be consumed while another proposal is open.
        context.Simulate();
        navigator.Simulate();
        Reject();
        navigator.ResolveAcceptedFramePosition(landing);
        navigator.CommitFrameMotion();
        context.LateSimulate();
        var arrived = navigator.LastCommittedCell!.Value;
        // Recheck current evidence even if the last commit certified arrival.
        navigator.SetTestPosition(landing + Vector3d.Up * Fixed64.MinIncrement);
        Reject();
        navigator.SetTestPosition(landing);
        navigator.SetGroundContact(landing.Y, Vector3d.Up);
        Reject();
        navigator.SyncCurrentTrekConditionToMotor();
        navigator.SetAirborne();
        Reject();
        navigator.SyncCurrentTrekConditionToMotor();
        fly.CanFly = false;
        Reject();
        fly.CanFly = true;
        fly.IsEnabled = false;
        Reject();
        navigator.Motor.Handler.Remove<FlyLocomotion>().Should().BeTrue();
        Reject();
        navigator.Motor.Handler.Install(new FlyLocomotion());
        navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.Success);
        navigator.PendingTransition.Should().BeNull();
        steering.CurrentQuery!.Value.Traversal.StartMedium.Should().Be(TraversalMedium.Gas);
        navigator.LastCommittedCell.Should().Be(arrived);
        navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.Stale);
        navigator.Reset();
        GridOccupantManager.GetOccupiedIndices(context.World, navigator).Should().BeEmpty();

        void Reject()
        {
            navigator.CompletePendingTransition(default).Should().Be(NavigationGuideStatus.Stale);
            navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.InvalidEnd);
            navigator.PendingTransition.Should().Be(action);
            steering.CurrentQuery!.Value.Traversal.StartMedium.Should().Be(TraversalMedium.Solid);
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
#endif
    public void RestoredTakeoffRequiresANewInstruction(PathAlgorithm algorithm, bool memoryPack)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var navigator = StartTakeoff(context, algorithm);
        var old = navigator.PendingTransition!.Value;
        navigator.ResolveAcceptedFramePosition(navigator.Position);
        navigator.CommitFrameMotion();
        context.LateSimulate();
        var record = SerializationUtility.SerializeRecord(navigator, memoryPack);
        SerializationUtility.PopulateRecord(navigator, record, memoryPack);
        navigator.PendingTransition.Should().BeNull();
        navigator.CompletePendingTransition(old).Should().Be(NavigationGuideStatus.Stale);
        navigator.Steering!.CurrentQuery!.Value.Traversal.StartMedium.Should().Be(TraversalMedium.Solid);
        context.Simulate();
        navigator.Simulate();
        var fresh = navigator.PendingTransition!.Value;
        fresh.Id.Should().Be(old.Id);
        navigator.SetAirborne();
        navigator.ResolveAcceptedFramePosition(fresh.DestinationPosition
            + Vector3d.Up * navigator.NavigationProfile.Shape.RootToFootOffsetY);
        navigator.CommitFrameMotion();
        context.LateSimulate();
        navigator.CompletePendingTransition(old).Should().Be(NavigationGuideStatus.Stale);
        navigator.PendingTransition.Should().Be(fresh);
        navigator.CompletePendingTransition(fresh).Should().Be(NavigationGuideStatus.Success);
        VerifyAirborneRestore(navigator, fresh, memoryPack);
        navigator.Reset();
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
#endif
    public void ClippedTakeoffRestoresPhysicalStateWithoutCompletingTheAction(PathAlgorithm algorithm, bool memoryPack)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var navigator = StartTakeoff(context, algorithm);
        var action = navigator.PendingTransition!.Value;
        navigator.SetAirborne();
        navigator.ResolveAcceptedFramePosition(navigator.Position + Vector3d.Up * Fixed64.Quarter);
        navigator.CommitFrameMotion();
        context.LateSimulate();
        navigator.Steering!.CurrentQuery!.Value.Traversal.StartMedium.Should().Be(TraversalMedium.Solid);
        navigator.PendingTransition.Should().Be(action);
        navigator.FootPosition.Should().NotBe(action.DestinationPosition);
        VerifyAirborneRestore(navigator, action, memoryPack);
        navigator.Reset();
    }

    private static void VerifyAirborneRestore(TestNavigator navigator, NavigationTransitionInstruction action, bool memoryPack)
    {
        var foot = navigator.FootPosition;
        var address = navigator.LastCommittedCell!.Value.Address;
        var record = SerializationUtility.SerializeRecord(navigator, memoryPack);
        SerializationUtility.PopulateRecord(navigator, record, memoryPack);
        navigator.PendingTransition.Should().BeNull();
        navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.Stale);
        navigator.LastCommittedCell!.Value.Address.Should().Be(address);
        navigator.LastCommittedCell.Value.Medium.Should().Be(TraversalMedium.Gas);
        var query = navigator.Steering!.CurrentQuery!.Value;
        query.Start.Position.Should().Be(foot);
        query.Traversal.StartMedium.Should().Be(TraversalMedium.Gas);
    }

    [Fact]
    public void GasExitRequiresFlightCapabilityEvenWhenTheMapDoesNot()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var navigator = StartTakeoff(context, PathAlgorithm.AStar, TraversalCapability.None);
        var action = navigator.PendingTransition!.Value;
        navigator.SetAirborne();
        navigator.ResolveAcceptedFramePosition(action.DestinationPosition + Vector3d.Up * navigator.BodyShape.RootToFootOffsetY);
        navigator.CommitFrameMotion();
        navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.InvalidEnd);
        navigator.PendingTransition.Should().Be(action);
        navigator.Reset();
    }

    private static TestNavigator StartTakeoff(TrailblazerWorldContext context, PathAlgorithm algorithm,
        TraversalCapability capability = TraversalCapability.Fly)
    {
        const string mapId = "takeoff";
        var configuration = new GridConfiguration(Vector3d.Zero, new Vector3d(1, 2, 1),
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: GridTopologyMetrics.Rectangular(Fixed64.One));
        context.World.TryAddGrid(configuration, out _).Should().BeTrue();
        configuration.TryNormalize(out var binding).Should().BeTrue();
        var destination = new VoxelIndex(0, 2, 0);
        var map = new NavigationMapBuilder(mapId, binding)
            .AddCell(default, GuidedPathTestScene.Cell(TraversalMedia.Solid))
            .AddCell(destination, GuidedPathTestScene.Cell(TraversalMedia.Gas))
            .AddTransition(new TraversalTransitionDefinition("fly-up", TraversalTransitionType.Takeoff,
                default, TraversalMedium.Solid, new NavigationCellAddress(mapId, destination),
                TraversalMedium.Gas, capability, actionCost: Fixed64.One))
            .Build();
        GuidedPathTestScene.PublishMapAndPolicy(context, map, 1, OverlayReplacementPolicy.Clear, 1, Policy, 2);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.One, Fixed64.Half),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid | TraversalMedia.Gas, capability);
        var start = GuidedPathTestScene.Anchor(binding, default);
        var end = GuidedPathTestScene.Anchor(binding, destination);
        var navigator = new TestNavigator(context);
        navigator.Setup(start + Vector3d.Up * profile.Shape.RootToFootOffsetY, profile);
        navigator.Initialize(new TrekCondition { Medium = TraversalMedium.Solid });
        navigator.ApplyGuidedTrekRequest(new PathQuery(new NavigationEndpoint(start, mapId),
            new NavigationEndpoint(end, mapId), profile, Policy.Key,
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Gas), algorithm, Budget, allowTransitions: true));
        navigator.Simulate();
        navigator.PendingTransition.Should().NotBeNull();
        return navigator;
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
    [InlineData(PathAlgorithm.AStar, false)]
    public void LadderIntoWaterRequiresCurrentSwimAdmission(PathAlgorithm algorithm, bool canSwim)
    {
        var water = new VoxelIndex(2, 0, 0);
        using var context = CreateLadderContext(default, water, new VoxelIndex(4, 0, 0), out var binding);
        PublishOverlay(context, 3, TraversalTransitionOverlayOperation.Upsert(LadderDown(default, water)));
        var profile = new NavigationAgentProfile(AgentProfile().Shape, Fixed64.Zero, Fixed64.Zero,
            TraversalMedia.Solid | TraversalMedia.Liquid, canSwim
                ? TraversalCapability.Climb | TraversalCapability.Swim : TraversalCapability.Climb);
        var source = GuidedPathTestScene.Anchor(binding, default);
        var navigator = new TestNavigator(context);
        navigator.Setup(source, profile);
        navigator.Initialize(new TrekCondition { Medium = TraversalMedium.Solid });
        navigator.ApplyGuidedTrekRequest(new PathQuery(new NavigationEndpoint(source, MapId),
            new NavigationEndpoint(GuidedPathTestScene.Anchor(binding, water), MapId), profile, Policy.Key,
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Liquid), algorithm, Budget, allowTransitions: true));
        navigator.Simulate();
        var action = navigator.PendingTransition!.Value;
        navigator.ResolveAcceptedFramePosition(action.DestinationPosition);
        navigator.SetWaterContact(action.DestinationPosition.Y + Fixed64.One);
        navigator.CommitFrameMotion();
        var handler = navigator.Motor!.Handler;
        handler.Water!.CanSwim = false;
        navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.InvalidEnd);
        handler.Water.CanSwim = true;
        handler.Water.IsEnabled = false;
        navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.InvalidEnd);
        handler.Remove<WaterLocomotion>();
        navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.InvalidEnd);
        navigator.PendingTransition.Should().Be(action);
        handler.Install(new WaterLocomotion());
        navigator.CompletePendingTransition(action).Should().Be(canSwim
            ? NavigationGuideStatus.Success : NavigationGuideStatus.InvalidEnd);
        navigator.PendingTransition.HasValue.Should().Be(!canSwim);
        navigator.Reset();
    }

    [Fact]
    public void DroppedLadder_ShouldCreateMoveAndRemoveOneHeldBidirectionalTransition()
    {
        VoxelIndex cliff = default;
        var water = new VoxelIndex(2, 0, 0);
        var movedWater = new VoxelIndex(4, 0, 0);
        using TrailblazerWorldContext context = CreateLadderContext(
            cliff,
            water,
            movedWater,
            out NormalizedGridConfiguration binding);
        PathQuery originalQuery = Query(
            binding,
            cliff,
            TraversalMedium.Solid,
            water,
            TraversalMedium.Liquid,
            TraversalMedia.Liquid);

        context.Guides.RequestGuide(originalQuery, out NavigationGuideLease? absent)
            .Should().Be(NavigationGuideStatus.NoPath);
        absent.Should().BeNull();

        PublishOverlay(
            context,
            sequence: 3,
            TraversalTransitionOverlayOperation.Upsert(LadderDown(cliff, water)),
            TraversalTransitionOverlayOperation.Upsert(LadderUp(cliff, water)));

        PathQuery reverseQuery = Query(
            binding,
            water,
            TraversalMedium.Liquid,
            cliff,
            TraversalMedium.Solid,
            TraversalMedia.Solid);
        context.Guides.RequestGuide(reverseQuery, out NavigationGuideLease? reverseAcquired)
            .Should().Be(NavigationGuideStatus.Success);
        using (NavigationGuideLease reverse = reverseAcquired!.Value)
        {
            NavigationTransitionInstruction climbUp =
                GuidedPathTestScene.AdvanceToTransition(reverse).Transition;
            climbUp.Id.Should().Be("ladder-up");
            climbUp.SourceMedium.Should().Be(TraversalMedium.Liquid);
            climbUp.DestinationMedium.Should().Be(TraversalMedium.Solid);
        }

        context.Guides.RequestGuide(originalQuery, out NavigationGuideLease? acquired)
            .Should().Be(NavigationGuideStatus.Success);
        using NavigationGuideLease completed = acquired!.Value;
        NavigationGuideStep action = GuidedPathTestScene.AdvanceToTransition(completed);
        action.Transition.Type.Should().Be(TraversalTransitionType.Climb);
        action.Transition.SourceMedium.Should().Be(TraversalMedium.Solid);
        action.Transition.DestinationMedium.Should().Be(TraversalMedium.Liquid);
        action.Transition.LocomotionHints.Should().Be(
            TraversalTransitionLocomotionHints.RequestClimb);
        completed.TryAdvanceStep().Should().Be(NavigationGuideStatus.Pending);

        completed.CompletePendingTransition(action.Transition)
            .Should().Be(NavigationGuideStatus.Success);
        completed.TryGetCurrentStep(out NavigationGuideStep destination)
            .Should().Be(NavigationGuideStatus.Success);
        destination.HasTransition.Should().BeFalse();
        destination.Address.Should().Be(new NavigationCellAddress(MapId, water));
        destination.Medium.Should().Be(TraversalMedium.Liquid);

        var navigator = new TestNavigator(context);
        navigator.Setup(
            GuidedPathTestScene.Anchor(binding, cliff),
            AgentProfile());
        navigator.Initialize(new TrekCondition { Medium = TraversalMedium.Solid });
        navigator.ApplyGuidedTrekRequest(originalQuery);
        navigator.Simulate();
        navigator.PendingTransition.Should().NotBeNull();
        NavigationTransitionInstruction heldInstruction =
            navigator.PendingTransition!.Value;
        navigator.CommitFrameMotion();

        PublishOverlay(
            context,
            sequence: 4,
            TraversalTransitionOverlayOperation.Upsert(LadderDown(cliff, movedWater)),
            TraversalTransitionOverlayOperation.Upsert(LadderUp(cliff, movedWater)));

        navigator.CompletePendingTransition(heldInstruction)
            .Should().Be(NavigationGuideStatus.Stale);
        navigator.PendingTransition.Should().Be(heldInstruction);
        navigator.Simulate();
        navigator.PendingTransition.Should().BeNull();
        context.Guides.RequestGuide(originalQuery, out NavigationGuideLease? movedAway)
            .Should().Be(NavigationGuideStatus.NoPath);
        movedAway.Should().BeNull();

        PathQuery movedQuery = Query(
            binding,
            cliff,
            TraversalMedium.Solid,
            movedWater,
            TraversalMedium.Liquid,
            TraversalMedia.Liquid);
        context.Guides.RequestGuide(movedQuery, out NavigationGuideLease? movedAcquired)
            .Should().Be(NavigationGuideStatus.Success);
        using NavigationGuideLease moved = movedAcquired!.Value;
        NavigationTransitionInstruction movedInstruction =
            GuidedPathTestScene.AdvanceToTransition(moved).Transition;

        PublishOverlay(
            context,
            sequence: 5,
            TraversalTransitionOverlayOperation.Suppress("ladder-down"),
            TraversalTransitionOverlayOperation.Suppress("ladder-up"));

        moved.Status.Should().Be(NavigationGuideStatus.Stale);
        moved.CompletePendingTransition(movedInstruction)
            .Should().Be(NavigationGuideStatus.Stale);
        context.Guides.RequestGuide(movedQuery, out NavigationGuideLease? removed)
            .Should().Be(NavigationGuideStatus.NoPath);
        removed.Should().BeNull();
    }

    [Fact]
    public void ImportedClimbShore_ShouldDriveTheExactNavigatorLocomotionHints()
    {
        VoxelIndex water = default;
        var climbShore = new VoxelIndex(1, 0, 0);
        using TrailblazerWorldContext context = CreateImportedShoreContext(
            water,
            climbShore,
            out NormalizedGridConfiguration binding);
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(
                Fixed64.One / (Fixed64)4,
                Fixed64.One,
                Fixed64.Zero),
            Fixed64.Zero,
            Fixed64.Zero,
            TraversalMedia.Solid | TraversalMedia.Liquid,
            TraversalCapability.Climb | TraversalCapability.Swim);
        Vector3d waterAnchor = GuidedPathTestScene.Anchor(binding, water);
        Vector3d shoreAnchor = GuidedPathTestScene.Anchor(binding, climbShore);
        var query = new PathQuery(
            new NavigationEndpoint(waterAnchor, "phase7-shore"),
            new NavigationEndpoint(shoreAnchor, "phase7-shore"),
            profile,
            Policy.Key,
            new TraversalIntent(TraversalMedium.Liquid, TraversalMedia.Solid),
            PathAlgorithm.AStar,
            Budget,
            allowTransitions: true);
        var navigator = new TestNavigator(context);
        navigator.Setup(waterAnchor, profile);
        navigator.Initialize(new TrekCondition { Medium = TraversalMedium.Liquid });
        navigator.ApplyGuidedTrekRequest(query);

        navigator.Simulate();

        navigator.PendingTransition.Should().NotBeNull();
        NavigationTransitionInstruction action = navigator.PendingTransition!.Value;
        action.Type.Should().Be(TraversalTransitionType.SwimExit);
        action.LocomotionHints.Should().Be(
            TraversalTransitionLocomotionHints.RequestClimb
            | TraversalTransitionLocomotionHints.PreserveClimbAfterCompletion);
        navigator.FrameRequest.Direction.Should().Be(Vector3d.Zero);
        navigator.FrameRequest.IsRequestingClimb.Should().BeTrue();

        navigator.ResolveAcceptedFramePosition(action.DestinationPosition);
        navigator.SetGroundContact(action.DestinationPosition.Y, new Vector3d(4, 1, 0).Normalized);
        navigator.CommitFrameMotion();
        navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.InvalidEnd);
        navigator.SetGroundContact(action.DestinationPosition.Y, Vector3d.Up, updateMotorState: true);
        navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.InvalidEnd);

        context.Simulate();
        navigator.Simulate();
        navigator.ResolveAcceptedFramePosition(action.DestinationPosition);
        navigator.CommitFrameMotion();
        navigator.SetGroundContact(action.DestinationPosition.Y, Vector3d.Zero);
        navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.InvalidEnd);
        navigator.SyncCurrentTrekConditionToMotor();
        navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.InvalidEnd);
        navigator.SetGroundContact(action.DestinationPosition.Y, Vector3d.Up, updateMotorState: true);
        navigator.CompletePendingTransition(action)
            .Should().Be(NavigationGuideStatus.Success);

        navigator.PendingTransition.Should().BeNull();
        navigator.FrameCondition.Medium.Should().Be(TraversalMedium.Solid);
        navigator.FrameRequest.IsRequestingClimb.Should().BeTrue();
        navigator.Steering!.CurrentQuery!.Value.Traversal.StartMedium
            .Should().Be(TraversalMedium.Solid);
    }

    private static TrailblazerWorldContext CreateLadderContext(
        VoxelIndex cliff,
        VoxelIndex water,
        VoxelIndex movedWater,
        out NormalizedGridConfiguration binding)
    {
        TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        var configuration = new GridConfiguration(
            Vector3d.Zero,
            new Vector3d(4, 0, 0),
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: GridTopologyMetrics.Rectangular(
                Fixed64.One,
                Fixed64.One,
                Fixed64.One));
        context.World.TryAddGrid(configuration, out _)
            .Should().BeTrue();
        configuration.TryNormalize(out binding).Should().BeTrue();

        NavigationCell solid = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        NavigationCell liquid = GuidedPathTestScene.Cell(TraversalMedia.Liquid);
        NavigationMap map = new NavigationMapBuilder(MapId, binding)
            .AddCell(cliff, solid)
            .AddCell(water, liquid)
            .AddCell(movedWater, liquid)
            .Build();
        GuidedPathTestScene.PublishMapAndPolicy(
            context,
            map,
            bakeVersion: 1,
            OverlayReplacementPolicy.Clear,
            mapSequence: 1,
            Policy,
            policySequence: 2);
        return context;
    }

    private static TrailblazerWorldContext CreateImportedShoreContext(
        VoxelIndex water,
        VoxelIndex climbShore,
        out NormalizedGridConfiguration binding)
    {
        TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        var configuration = new GridConfiguration(
            Vector3d.Zero,
            Vector3d.Right,
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: GridTopologyMetrics.Rectangular(Fixed64.One));
        context.World.TryAddGrid(configuration, out _)
            .Should().BeTrue();
        configuration.TryNormalize(out binding).Should().BeTrue();
        NavigationMap map = NavigationMapTokenImporter.ImportRectangular(
            "phase7-shore",
            configuration,
            new string[,,] { { { "L!" } }, { { "LC!" } } },
            NavigationTokenLegend.CreateBuiltIn(Fixed64.One, Fixed64.One));
        GuidedPathTestScene.PublishMapAndPolicy(
            context,
            map,
            bakeVersion: 1,
            OverlayReplacementPolicy.Clear,
            mapSequence: 1,
            Policy,
            policySequence: 2);
        return context;
    }

    private static TraversalTransitionDefinition LadderDown(
        VoxelIndex cliff,
        VoxelIndex water) => new(
        "ladder-down",
        TraversalTransitionType.Climb,
        cliff,
        TraversalMedium.Solid,
        new NavigationCellAddress(MapId, water),
        TraversalMedium.Liquid,
        TraversalCapability.Climb,
        locomotionHints: TraversalTransitionLocomotionHints.RequestClimb);

    private static TraversalTransitionDefinition LadderUp(
        VoxelIndex cliff,
        VoxelIndex water) => new(
        "ladder-up",
        TraversalTransitionType.Climb,
        water,
        TraversalMedium.Liquid,
        new NavigationCellAddress(MapId, cliff),
        TraversalMedium.Solid,
        TraversalCapability.Climb,
        locomotionHints: TraversalTransitionLocomotionHints.RequestClimb);

    private static PathQuery Query(
        NormalizedGridConfiguration binding,
        VoxelIndex start,
        TraversalMedium startMedium,
        VoxelIndex end,
        TraversalMedium endMedium,
        TraversalMedia targetMedia)
    {
        NavigationAgentProfile profile = AgentProfile();
        return new PathQuery(
            new NavigationEndpoint(
                GuidedPathTestScene.Anchor(binding, start),
                MapId),
            new NavigationEndpoint(
                GuidedPathTestScene.Anchor(binding, end),
                MapId),
            profile,
            Policy.Key,
            new TraversalIntent(startMedium, targetMedia),
            PathAlgorithm.AStar,
            Budget,
            allowTransitions: true);
    }

    private static NavigationAgentProfile AgentProfile() => new(
            new KinematicBodyShape(
                Fixed64.One / (Fixed64)4,
                Fixed64.One,
                Fixed64.Zero),
            Fixed64.Zero,
            Fixed64.Zero,
            TraversalMedia.Solid | TraversalMedia.Liquid,
            TraversalCapability.Climb | TraversalCapability.Swim);

    private static void PublishOverlay(
        TrailblazerWorldContext context,
        long sequence,
        params TraversalTransitionOverlayOperation[] transitions)
    {
        var operation = new NavigationOverlayCommitOperation(
            new PreparedNavigationOverlay(
                new NavigationOverlayTransaction(
                    new[]
                    {
                        new NavigationMapOverlayDelta(
                            MapId,
                            transitions: transitions)
                    })),
            sequence,
            effectiveFrame: context.FrameCount + 1);
        context.Pathing.Admit(operation).Should().BeTrue();
        GuidedPathTestScene.AdvanceUntilApplied(context, operation.Receipt);
    }
}
