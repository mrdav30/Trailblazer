using System.Collections.Generic;
using FixedMathSharp;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Trailblazer.Tests.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Checks the same deck, water and shore through each spatial integration.</content>
public sealed partial class NavigationTransitionSimulationTests
{
    private static readonly Vector3d DeckStep = Vector3d.Right * Fixed64.Quarter;
    private static readonly Vector3d Pool = Vector3d.Down * Fixed64.Half;
    private static readonly Vector3d Bank = Pool + Vector3d.Right;

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void ShoreExitIsAvailableWithoutAController(PathAlgorithm algorithm)
    {
        using var context = ShoreScene();
        var query = ShoreRoute(algorithm);
        if (algorithm == PathAlgorithm.AStar)
        {
            Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestGuide(query, out var acquired));
            using var path = acquired!.Value;
            Check(GuidedPathTestScene.AdvanceToTransition(path).Transition);
        }
        else
        {
            Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestFlowField(query, out var acquired));
            using var flow = acquired!.Value;
            var budget = new GuideSampleWorkBudget(256, 256, 16, 64, 64, 256, 4);
            Assert.Equal(NavigationGuideStatus.Success, flow.TrySample(Pool, budget, out var sample));
            Check(sample.Transition);
        }

        static void Check(NavigationTransitionInstruction action)
        {
            Assert.Equal(TraversalTransitionType.SwimExit, action.Type);
            Assert.Equal(Pool, action.SourcePosition);
            Assert.Equal(Bank, action.DestinationPosition);
            Assert.True(action.LocomotionHints.HasFlag(TraversalTransitionLocomotionHints.RequestClimb));
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void MaplessMotorReplaysDeckSwimAndShoreGrip(bool memoryPack)
    {
        var uninterrupted = Travel(null, false, false, memoryPack);
        Assert.Equal(uninterrupted, Travel(null, false, true, memoryPack));
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false, false)]
    [InlineData(PathAlgorithm.AStar, true, false)]
    [InlineData(PathAlgorithm.FlowField, false, false)]
    [InlineData(PathAlgorithm.FlowField, true, false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(PathAlgorithm.AStar, false, true)]
    [InlineData(PathAlgorithm.AStar, true, true)]
    [InlineData(PathAlgorithm.FlowField, false, true)]
    [InlineData(PathAlgorithm.FlowField, true, true)]
#endif
    public void ShoreJourneyReplaysAcceptedFramesAndCompletesTheExitOnce(
        PathAlgorithm algorithm, bool scheduled, bool memoryPack)
    {
        var uninterrupted = Travel(algorithm, scheduled, false, memoryPack);
        Assert.Equal(uninterrupted, Travel(algorithm, scheduled, true, memoryPack));
        if (!scheduled)
        {
            var direct = Travel(null, false, false, memoryPack);
            Assert.Equal(direct, uninterrupted.ConvertAll(frame => frame with { Occupied = null }));
        }

        // A restored hold needs a new lease. Scheduled acquisition may add stationary frames.
        Travel(algorithm, scheduled, false, memoryPack, restoreAction: true);
    }

    private static TrailblazerWorldContext ShoreScene() =>
        CreateImportedShoreContext(default, new VoxelIndex(1, 0, 0), out _);

    private static PathQuery ShoreRoute(PathAlgorithm algorithm) => new(
        new NavigationEndpoint(Pool, "phase7-shore"),
        new NavigationEndpoint(Bank, "phase7-shore"),
        AgentProfile(), Policy.Key, new TraversalIntent(TraversalMedium.Liquid, TraversalMedia.Solid),
        algorithm, Budget, allowTransitions: true);

    private static TrekCondition Support(Vector3d normal, Vector3d? deck = null) => new()
    {
        Medium = TraversalMedium.Solid,
        SurfaceLevel = Pool.Y,
        GroundState = new GroundCondition
        {
            SurfaceNormal = normal,
            Platform = deck.HasValue
                ? new PlatformSnapshot(7, MockMotorAgentTestFactory.CreatePlatformTransform(deck.Value))
                : default,
            MotionTransferState = deck.HasValue ? MotionTransfer.PermaTransfer : MotionTransfer.None
        }
    };

    private sealed record ShoreFrame(Vector3d Target, Vector3d Accepted, Vector3d Velocity,
        TrekCondition? Previous, TrekCondition Current, bool Swimming, bool Climbing,
        bool Grounded, bool SwimIntent, bool ClimbIntent, string Events, VoxelIndex? Occupied);

    private static List<ShoreFrame> Travel(PathAlgorithm? algorithm, bool scheduled, bool restore, bool memoryPack,
        bool restoreAction = false)
    {
        using var context = algorithm.HasValue ? ShoreScene() : TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var position = Pool - DeckStep;
        var initial = Support(Vector3d.Up, Vector3d.Zero);
        var water = new TrekCondition { Medium = TraversalMedium.Liquid, SurfaceLevel = Fixed64.Zero };
        var host = algorithm.HasValue ? new TestNavigator(context) : null;
        host?.Activate(initial, position, AgentProfile());
        var motor = host?.Motor ?? new NavMotor(context, initial);
        var frames = new List<ShoreFrame>();
        var events = new List<string>();
        motor.Events.OnStartSwim = () => events.Add("swim");
        motor.Events.OnStopSwim = () => events.Add("dry");
        motor.Events.OnStartClimb = _ => events.Add("grip");
        motor.Events.OnStopClimb = () => events.Add("release");
        try
        {
            // Establish the moving anchor, then accept its quarter-unit carry into water.
            Step(position, Support(Vector3d.Up, DeckStep));
            Step(Pool, water, swim: true);
            Assert.Equal(Pool.X, frames[1].Target.X);
            Assert.False(motor.Handler.Platform.IsActive);
            Assert.True(motor.Handler.Water!.IsSwimming);
            Assert.Equal("swim", frames[1].Events);

            motor.ConfigureLocomotions(builder => builder.WithoutFly());
            Assert.Null(motor.Handler.Fly);
            if (restore)
                RestoreCheckpoint();
            Step(Pool, water, swim: true);

            if (host != null)
            {
                if (scheduled)
                    host.Steering!.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
                host.ApplyGuidedTrekRequest(ShoreRoute(algorithm!.Value), isRequestingSwim: true);
            }

            // Wait at the source. A held action asks the host for the shore trajectory.
            AwaitShore();
            var held = host?.PendingTransition;
            if (host != null)
            {
                Assert.NotNull(held);
                Assert.Equal(TraversalTransitionType.SwimExit, held.Value.Type);
                Assert.Equal(NavigationGuideStatus.InvalidEnd, host.CompletePendingTransition(held.Value));
                Assert.Equal(TraversalMedium.Liquid, host.Steering!.CurrentQuery!.Value.Traversal.StartMedium);
                if (restoreAction)
                {
                    var old = held.Value;
                    RestoreCheckpoint();
                    Assert.Null(host.PendingTransition);
                    Assert.Equal(NavigationGuideStatus.Stale, host.CompletePendingTransition(old));
                    AwaitShore();
                    held = host.PendingTransition;
                    Assert.NotNull(held);
                    Assert.Equal(old.Id, held.Value.Id);
                    Assert.Equal(NavigationGuideStatus.Stale, host.CompletePendingTransition(old));
                    Assert.Equal(held, host.PendingTransition);
                }
            }

            // The host reaches the bank, but the first sample has no walkable normal.
            motor.Handler.Climb!.ClimbResolver = new ShoreGrip();
            Step(Bank, Support(Vector3d.Zero), swim: true, climb: true);
            Assert.Equal("dry", frames[^1].Events);
            Assert.False(motor.IsGrounded);
            if (host != null)
                Assert.Equal(NavigationGuideStatus.InvalidEnd, host.CompletePendingTransition(held!.Value));

            Step(Bank, Support(Vector3d.Up), swim: true, climb: true);
            Assert.True(motor.IsClimbing);
            Assert.Equal("grip", frames[^1].Events);
            if (host != null)
            {
                Assert.Equal(NavigationGuideStatus.Success, host.CompletePendingTransition(held!.Value));
                Assert.Equal(NavigationGuideStatus.Stale, host.CompletePendingTransition(held.Value));
                Assert.Equal(TraversalMedium.Solid, host.Steering!.CurrentQuery!.Value.Traversal.StartMedium);
                host.ApplyInputTrekRequest();
            }
            Step(Bank, Support(Vector3d.Up));
            Assert.True(motor.IsGrounded);
            Assert.Equal("release", frames[^1].Events);
            return frames;
        }
        finally { host?.Reset(); }

        void AwaitShore()
        {
            Step(Pool, water, swim: true, climb: true);
            if (!scheduled)
                return;

            Assert.Null(host!.PendingTransition);
            // Count committed frames, not polls. Keep swimming while the scheduler works.
            for (int frame = 0; frame < 256 && host.PendingTransition == null; frame++)
            {
                Assert.True(host.Steering!.IsAwaitingGuidance);
                Step(Pool, water, swim: true);
            }
        }

        void RestoreCheckpoint()
        {
            Chronicler.IRecordable actor = host == null ? motor : host;
            SerializationUtility.PopulateRecord(actor, SerializationUtility.SerializeRecord(actor, memoryPack), memoryPack);
            Assert.Equal(frames[^1].Previous, motor.CurrentState.PreviousState);
            Assert.Equal(water, motor.CurrentState.ToTrekCondition());
            Assert.Null(motor.Handler.Fly);
        }

        void Step(Vector3d accepted, TrekCondition contact, bool swim = false, bool climb = false)
        {
            context.Simulate();
            events.Clear();
            Vector3d target;
            VoxelIndex? occupied = null;
            if (host == null)
            {
                var intent = new TrekRequest { Origin = position, IsRequestingSwim = swim, IsRequestingClimb = climb };
                Assert.True(motor.TryTraversal(intent, out var move, out var carry, out _));
                target = position + move + carry;
                motor.FinalizeTraversal(accepted, position, FixedQuaternion.Identity, contact, acceptedExternalDisplacement: carry);
            }
            else
            {
                if (!host.IsGuided)
                    host.ApplyInputTrekRequest(isRequestingSwim: swim);
                host.Simulate();
                target = host.RequestedFramePosition;
                Assert.Equal(swim, host.FrameRequest.IsRequestingSwim);
                climb = host.FrameRequest.IsRequestingClimb;
                Assert.Equal(host.PendingTransition.HasValue, climb);
                host.ResolveAcceptedFramePosition(accepted);
                host.ReplaceTrekCondition(contact, updateMotorState: false);
                host.CommitFrameMotion();
                Assert.Equal(accepted, host.Position);
                Assert.Equal((accepted - position) * 16, host.Velocity);
                occupied = Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, host)).VoxelIndex;
                Assert.Equal(accepted == Bank ? new VoxelIndex(1, 0, 0) : default, occupied);
                Assert.Equal(occupied, host.LastCommittedCell!.Value.Address.Index);
            }
            context.LateSimulate();
            Assert.Equal(contact, motor.CurrentState.ToTrekCondition());
            Assert.True(motor.Handler.Water!.CanSwim);
            Assert.True(motor.Handler.Climb!.CanClimb);
            frames.Add(new(target, accepted, motor.Handler.Move.FrameVelocity, motor.CurrentState.PreviousState,
                contact, motor.Handler.Water!.IsSwimming, motor.IsClimbing, motor.IsGrounded,
                swim, climb, string.Join(",", events), occupied));
            position = accepted;
        }
    }

    private sealed class ShoreGrip : IClimbAffordanceResolver
    {
        public bool TryResolveClimbAffordance(TrekRequest request, TransitState currentState, out ClimbAffordanceSnapshot snapshot)
        {
            snapshot = new ClimbAffordanceSnapshot(ClimbAffordanceKind.Surface, Bank, Vector3d.Backward, Vector3d.Up,
                affordanceId: 7);
            return true;
        }
    }
}
