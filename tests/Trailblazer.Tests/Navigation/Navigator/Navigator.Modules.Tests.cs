using System;
using System.Text.Json;
using Chronicler.Serialization;
using FixedMathSharp;
using GridForge.Grids;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public partial class NavigatorTests
{
    [Theory]
    [InlineData(8)]
    [InlineData(32)]
    public void MotorlessStepUsesWorldDistanceOnceAndStopsAtTheFootTarget(int frameRate)
    {
        var context = TestWorld.Context;
        context.SetFrameRate(frameRate);
        var (start, middle, _) = PublishGraphLine(1);
        var profile = PathTestFactory.DefaultNavigationProfile;
        var actor = new TestNavigator();
        actor.Activate(context, Flat(start.Y), start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile, modules: NavigatorModules.Steering);
        try
        {
            // Flow aims at the cell center. A* may stop at the shared face half a unit away,
            // which would cap the 8 Hz stride before this test can check its units.
            actor.ApplyGuidedTrekRequest(WithRayBudget(CreateSurfaceQuery(start, middle, profile, PathAlgorithm.FlowField)));
            var budget = (Fixed64)6 * context.DeltaTime;
            actor.SelectHostDisplacement = suggested =>
            {
                Assert.Equal(Vector3d.Right * budget, suggested);
                return suggested * Fixed64.Half;
            };
            context.Simulate();
            actor.Simulate(budget);
            actor.LateSimulate();
            context.LateSimulate();
            Assert.Equal(start + Vector3d.Right * (budget * Fixed64.Half), actor.FootPosition);
            Assert.Equal(Vector3d.Right * (Fixed64)3, actor.Velocity);

            actor.SelectHostDisplacement = null;
            context.Simulate();
            actor.Simulate(Fixed64.Two);
            actor.LateSimulate();
            context.LateSimulate();
            Assert.Equal(middle, actor.FootPosition);
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void ZeroBudgetStillPreparesTheMotorlessFrameAndForwardsZeroTravel()
    {
        var context = TestWorld.Context;
        var actor = new ReusableNavigator();
        actor.Activate(context, Flat(), Vector3d.Zero, PathTestFactory.DefaultNavigationProfile,
            modules: NavigatorModules.Turning);
        try
        {
            actor.ApplyInputTrekRequest(Vector3d.Right);
            context.Simulate();
            actor.Simulate();
            Assert.True(actor.HasPreparedFrame);
            Assert.Equal(1, actor.ZeroTravelCalls);
            context.LateSimulate();

            context.Simulate();
            Assert.Throws<InvalidOperationException>(actor.LateSimulate);
            actor.AbortFrameMotion();
            actor.AddPositionDelta(Vector3d.Forward);
            actor.Simulate(Fixed64.Zero);
            actor.LateSimulate();
            context.LateSimulate();
            Assert.Equal(2, actor.ZeroTravelCalls);
            Assert.Equal(Vector3d.Forward, actor.Position);
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void MotorlessManualStepsValidateTravelAndPreserveAnalogInput()
    {
        var context = TestWorld.Context;
        var actor = new TestNavigator();
        actor.Activate(context, Flat(), Vector3d.Right, PathTestFactory.DefaultNavigationProfile, modules: NavigatorModules.Motor);
        try
        {
            context.Simulate();
            Assert.Throws<InvalidOperationException>(() => actor.Simulate(Fixed64.One));
            actor.Initialize(Flat(), NavigatorModules.Turning);
            Assert.Throws<ArgumentOutOfRangeException>(() => actor.Simulate(-Fixed64.One));
            actor.SelectHostDisplacement = _ => new Vector3d(Fixed64.MaxValue, default, default);
            Assert.Throws<OverflowException>(actor.Simulate);
            Assert.False(actor.HasPreparedFrame);
            Assert.Throws<OverflowException>(() => actor.Simulate(Fixed64.One));
            actor.SelectHostDisplacement = null;
            actor.ApplyInputTrekRequest(new Vector3d(Fixed64.MaxValue, Fixed64.MaxValue, default));
            Assert.Throws<OverflowException>(() => actor.Simulate(Fixed64.One));
            Assert.False(actor.HasPreparedFrame);
            actor.ApplyInputTrekRequest(Vector3d.Right * Fixed64.Half);
            actor.Simulate(Fixed64.Half);
            actor.LateSimulate();
            context.LateSimulate();
            Assert.Equal(Vector3d.Right * (Fixed64.One + Fixed64.Quarter), actor.Position);
        }
        finally { actor.Reset(); }
    }

    [Theory]
    [InlineData(NavigatorModules.Motor)]
    [InlineData(NavigatorModules.Turning)]
    [InlineData(NavigatorModules.Steering)]
    [InlineData(NavigatorModules.Motor | NavigatorModules.Turning)]
    [InlineData(NavigatorModules.Motor | NavigatorModules.Steering)]
    [InlineData(NavigatorModules.Steering | NavigatorModules.Turning)]
    [InlineData(NavigatorModules.All)]
    public void InstalledModulesOwnOnePreparedFrameAndOneOccupancyHandoff(NavigatorModules modules)
    {
        var context = TestWorld.Context;
        var (start, middle, end) = PublishGraphLine(1);
        var profile = PathTestFactory.DefaultNavigationProfile;
        var origin = start + Vector3d.Up * profile.Shape.RootToFootOffsetY;
        var actor = new TestNavigator();
        actor.Activate(context, Flat(start.Y), origin, profile, modules: modules);
        try
        {
            Assert.Equal(modules, actor.Modules);
            Assert.Equal(modules.HasFlag(NavigatorModules.Steering), actor.Steering != null);
            Assert.Equal(modules.HasFlag(NavigatorModules.Turning), actor.Turning != null);
            Assert.Equal(modules.HasFlag(NavigatorModules.Motor), actor.Motor != null);
            using var payload = JsonDocument.Parse(JsonRecordSerializer.Serialize(actor));
            Assert.Equal(actor.Steering != null, payload.RootElement.TryGetProperty("Steering", out _));
            Assert.Equal(actor.Steering != null, payload.RootElement.TryGetProperty("PathSession", out _));
            Assert.Equal(actor.Turning != null, payload.RootElement.TryGetProperty("Turning", out _));
            Assert.Equal(actor.Motor != null, payload.RootElement.TryGetProperty("Motor", out _));
            if (actor.Turning == null)
            {
                Assert.False(actor.FaceMovement);
                Assert.Throws<InvalidOperationException>(() => actor.FaceMovement = true);
                Assert.False(payload.RootElement.TryGetProperty("FaceMovement", out _));
            }
            SerializationUtility.PopulateRecord(actor, payload.RootElement.GetRawText(), false);
            var query = CreateSurfaceQuery(start, end, profile);
            TrekSpeed? speed = actor.Motor == null ? null : TrekSpeed.Fast;
            if (actor.Steering == null)
            {
                Assert.Throws<InvalidOperationException>(() => actor.ApplyGuidedTrekRequest(query));
                Assert.Throws<InvalidOperationException>(actor.PrewarmMovementGroup);
                actor.ApplyInputTrekRequest(Vector3d.Right, speed);
            }
            else
                actor.ApplyGuidedTrekRequest(query, speed);

            int prepares = 0;
            if (actor.Motor == null)
                actor.SelectHostDisplacement = suggested =>
                {
                    Assert.Equal(Vector3d.Right * Fixed64.Quarter, suggested);
                    Assert.Throws<InvalidOperationException>(actor.Simulate);
                    prepares++;
                    return middle - start;
                };
            if (actor.Turning != null)
                actor.Turning.Settings = TurnSettings.Immediate;
            int commits = 0;
            actor.CommittedCellChanged += _ =>
            {
                Assert.False(actor.HasPreparedFrame);
                Assert.Throws<InvalidOperationException>(actor.LateSimulate);
                Assert.Equal(NavigationProfileReplacementStatus.UnsafeLifecycle, actor.TryReplaceNavigationProfile(profile));
                commits++;
            };
            context.Simulate();
            Prepare();
            Assert.True(actor.HasPreparedFrame);
            Assert.Throws<InvalidOperationException>(actor.Simulate);
            Assert.Throws<InvalidOperationException>(() => actor.ApplyInputTrekRequest());
            Assert.Equal(NavigationProfileReplacementStatus.UnsafeLifecycle, actor.TryReplaceNavigationProfile(profile));
            actor.AcceptPosition(origin);
            Assert.False(actor.HasPreparedFrame);
            Assert.Throws<InvalidOperationException>(actor.LateSimulate);
            Assert.Equal(Vector3d.Zero, actor.Velocity);
            Assert.Equal(actor.Turning == null ? FixedQuaternion.Identity : FixedQuaternion.FromDirection(Vector3d.Right), actor.Rotation);
            context.LateSimulate();

            context.Simulate();
            if (actor.Steering == null)
                actor.ApplyInputTrekRequest(Vector3d.Right, speed);
            Prepare();
            actor.AcceptPosition(origin + (middle - start));
            context.LateSimulate();
            Assert.Equal(middle, actor.FootPosition);
            Assert.Equal((middle - start) * context.InvDeltaTime, actor.Velocity);
            Assert.Equal(1, commits);
            Assert.Equal(actor.Motor == null ? 2 : 0, prepares);
            Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, actor));

            void Prepare()
            {
                if (actor.Motor == null)
                    actor.Simulate(Fixed64.Quarter);
                else
                    actor.Simulate();
            }
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void HostVehicleUsesTheContactMediumForPitchAndRetiresFailedOrStaleMotion()
    {
        var context = TestWorld.Context;
        var actor = new TestNavigator();
        var origin = Vector3d.Up;
        var direction = Vector3d.Right + Vector3d.Up;
        var profile = PathTestFactory.DefaultNavigationProfile;
        Assert.Throws<ArgumentOutOfRangeException>(() => actor.Activate(context, Flat(), origin, profile, modules: 0));
        Assert.Throws<InvalidOperationException>(() => actor.SelectHostDisplacement = null);
        actor.Activate(context, Flat(), origin, profile, modules: NavigatorModules.Turning);
        try
        {
            actor.Turning!.Settings = TurnSettings.Immediate;
            Assert.Throws<InvalidOperationException>(() => actor.ApplyInputTrekRequest(isRequestingJump: true));
            Assert.Throws<InvalidOperationException>(() => actor.SetAirborne(updateMotorState: true));
            actor.ApplyInputTrekRequest(direction);
            context.Simulate();
            actor.Simulate();
            Assert.Equal(FixedQuaternion.FromDirection(Vector3d.Right), actor.ProposedRotation);
            Assert.Throws<InvalidOperationException>(() => actor.SelectHostDisplacement = _ => default);
            actor.LateSimulate();
            context.LateSimulate();
            Assert.Equal(origin, actor.Position);

            actor.SetAirborne();
            actor.ApplyInputTrekRequest(direction);
            actor.SelectHostDisplacement = _ => throw new ArgumentException();
            context.Simulate();
            Assert.Throws<ArgumentException>(actor.Simulate);
            Assert.False(actor.HasPreparedFrame);
            Assert.Throws<InvalidOperationException>(actor.LateSimulate);
            context.LateSimulate();

            actor.SelectHostDisplacement = suggested =>
            {
                Assert.Equal(Vector3d.Zero, suggested);
                return direction;
            };
            context.Simulate();
            actor.Simulate();
            Assert.Equal(FixedQuaternion.FromDirection(direction), actor.ProposedRotation);
            context.LateSimulate();
            context.Simulate();
            Assert.Throws<InvalidOperationException>(actor.LateSimulate);
            Assert.Equal(origin, actor.Position);
            actor.AbortFrameMotion();
            Assert.False(actor.HasPreparedFrame);
            actor.Simulate();
            actor.LateSimulate();
            context.LateSimulate();
            Assert.Equal(FixedQuaternion.FromDirection(direction), actor.Rotation);
            Assert.Equal(origin + direction, actor.Position);
        }
        finally { actor.Reset(); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SteeringOnlyActionRequiresCommittedLandingAndHostPermission(bool solidExit)
    {
        var context = TestWorld.Context;
        var (start, end, _) = PublishTransitionGraph(solidExit: solidExit);
        var profile = PathTestFactory.DefaultNavigationProfile;
        var actor = new TestNavigator();
        var root = start + Vector3d.Up * profile.Shape.RootToFootOffsetY;
        actor.Activate(context, Flat(start.Y), root, profile, modules: NavigatorModules.Steering);
        try
        {
            var query = new PathQuery(
                new NavigationEndpoint(start, "navigator-transition"), new NavigationEndpoint(end, "navigator-transition"),
                profile, new NavigationAreaPolicyKey("navigator-test", 1),
                new TraversalIntent(TraversalMedium.Solid, solidExit ? TraversalMedia.Solid : TraversalMedia.Gas),
                PathAlgorithm.AStar, new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 0, 1024, 32),
                allowTransitions: true);
            actor.ApplyGuidedTrekRequest(query);
            Assert.Throws<InvalidOperationException>(() => actor.ApplyGuidedTrekRequest(query, TrekSpeed.Fast));
            Assert.Throws<InvalidOperationException>(() => actor.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Stationary));
            Assert.Throws<InvalidOperationException>(() => actor.SetGuidedTrekSpeed(TrekSpeed.Fast));
            Assert.Throws<InvalidOperationException>(() => actor.ApplyInputTrekRequest(facingDirection: Vector3d.Left));
            Assert.True(actor.IsGuided);
            actor.SelectHostDisplacement = suggested =>
            {
                Assert.Equal(Vector3d.Zero, suggested);
                Assert.Throws<InvalidOperationException>(() => actor.Steering!.Simulate(actor, out _));
                var held = actor.PendingTransition!.Value;
                Assert.Equal(NavigationGuideStatus.InvalidEnd, actor.CompletePendingTransition(held, true));
                return held.DestinationPosition - actor.FootPosition;
            };

            context.Simulate();
            actor.Simulate();
            var action = actor.PendingTransition!.Value;
            actor.AcceptPosition(root);
            context.LateSimulate();
            Assert.Equal(NavigationGuideStatus.InvalidEnd, actor.CompletePendingTransition(action, true));
            context.Simulate();
            actor.Simulate();
            if (solidExit)
                actor.SetGroundContact(end.Y, Vector3d.Up);
            else
                actor.SetAirborne();
            actor.LateSimulate();
            context.LateSimulate();
            Assert.Equal(end, actor.FootPosition);
            Assert.Equal(NavigationGuideStatus.InvalidEnd, actor.CompletePendingTransition(action));
            if (solidExit)
            {
                actor.SetGroundContact(end.Y, Vector3d.Zero);
                Assert.Equal(NavigationGuideStatus.InvalidEnd, actor.CompletePendingTransition(action, true));
                actor.SetGroundContact(end.Y, Vector3d.Up);
            }
            Assert.Equal(NavigationGuideStatus.Success, actor.CompletePendingTransition(action, true));
            Assert.Null(actor.PendingTransition);
        }
        finally { actor.Reset(); }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void SteeringOnlyRestorePreservesShellBindingsAndReacquiresFromCommittedFoot(bool memoryPack)
    {
        var context = TestWorld.Context;
        var (start, middle, end) = PublishGraphLine(1);
        var profile = PathTestFactory.DefaultNavigationProfile;
        var origin = start + Vector3d.Up * profile.Shape.RootToFootOffsetY;
        var actor = new TestNavigator();
        actor.Activate(context, Flat(start.Y), origin, profile, modules: NavigatorModules.Steering);
        try
        {
            actor.Steering!.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
            actor.ApplyGuidedTrekRequest(WithRayBudget(CreateSurfaceQuery(start, end, profile, mapId: "navigator-graph")));
            context.Simulate();
            actor.Simulate();
            actor.LateSimulate();
            context.LateSimulate();
            var payload = SerializationUtility.SerializeRecord(actor, memoryPack);
            var powered = SerializationUtility.SetPayloadValue(payload, memoryPack, 1L, "FrameRequest", "RequestedSpeed");
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(actor, powered, memoryPack));
            Assert.True(actor.IsGuided);
            Assert.Equal(start, actor.FootPosition);
            actor.Reset();
            actor.Activate(context, Flat(start.Y), origin, profile, modules: NavigatorModules.Motor);
            var forged = SerializationUtility.SetPayloadValue(payload, memoryPack, NavigatorModules.Motor, "Modules");
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(actor, forged, memoryPack));
            actor.Initialize(Flat(start.Y));
            Assert.Throws<InvalidOperationException>(() => actor.SelectHostDisplacement = _ => default);
            context.Simulate();
            actor.Simulate();
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(actor, payload, memoryPack));
            Assert.True(actor.HasPreparedFrame);
            actor.LateSimulate();
            context.LateSimulate();

            actor.Initialize(Flat(start.Y), NavigatorModules.Steering);
            int samples = 0;
            actor.SelectHostDisplacement = suggested =>
            {
                samples++;
                return suggested;
            };
            SerializationUtility.PopulateRecord(actor, payload, memoryPack);
            Assert.True(actor.IsActive);
            Assert.True(actor.IsGuided);
            Assert.Equal(NavigationAcquisitionMode.Scheduled, actor.Steering!.AcquisitionMode);
            Assert.Null(actor.Motor);
            Assert.Null(actor.Turning);
            for (int frame = 0; frame < 64 && actor.FootPosition == start; frame++)
            {
                context.Simulate();
                actor.Simulate((middle - start).Magnitude);
                actor.LateSimulate();
                context.LateSimulate();
                Assert.Equal(frame + 1, samples);
            }
            Assert.Equal(middle, actor.FootPosition);
            actor.ApplyInputTrekRequest();
            Assert.False(actor.IsGuided);
            actor.Reset();
            Assert.Null(actor.SelectHostDisplacement);
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void ReinitializingReleasesLiveMotorSlotsAndPreservesTheOldSelectionOnFactoryFailure()
    {
        var context = TestWorld.Context;
        var actor = new ReusableNavigator { FaceMovement = false };
        Assert.False(actor.FaceMovement);
        actor.Activate(context, Flat(), Vector3d.Zero, PathTestFactory.DefaultNavigationProfile, modules: NavigatorModules.Motor);
        try
        {
            actor.NotifyCollision();
            var delta = FixedQuaternion.FromDirection(Vector3d.Right);
            actor.ApplyRotationDelta(delta);
            actor.Simulate();
            actor.LateSimulate();
            Assert.Equal(delta, actor.Rotation);
            actor.Initialize(Flat(), NavigatorModules.Turning);
            Assert.True(actor.FaceMovement);
            actor.LateSimulate();
            actor.FaceMovement = false;
            actor.SelectHostDisplacement = _ => Vector3d.Left;
            var turn = actor.Turning;
            actor.FailCreation = true;
            Assert.Throws<ArgumentException>(() => actor.Initialize(Flat()));
            Assert.Equal(NavigatorModules.Turning, actor.Modules);
            Assert.Same(turn, actor.Turning);
            Assert.NotNull(actor.SelectHostDisplacement);
            actor.FailCreation = false;
            actor.Initialize(Flat());
            Assert.Null(actor.SelectHostDisplacement);
            Assert.True(actor.FaceMovement);
            Assert.Same(actor.Profile.Move, actor.Motor!.Handler.Move);
        }
        finally { actor.Reset(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManualInputDoesNotLeakAcrossAStopCallbackThatRetiresItsInstallation(bool reinstall)
    {
        var (start, _, end) = PublishGraphLine(1);
        var actor = new TestNavigator();
        var profile = PathTestFactory.DefaultNavigationProfile;
        actor.Activate(TestWorld.Context, Flat(start.Y), start + Vector3d.Up * profile.Shape.RootToFootOffsetY, profile);
        try
        {
            actor.ApplyGuidedTrekRequest(CreateSurfaceQuery(start, end, profile));
            actor.Steering!.Events.OnStopMove += () =>
            {
                if (reinstall)
                    actor.Initialize(Flat(start.Y), NavigatorModules.Turning);
                else
                    actor.Reset();
            };
            actor.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast, isRequestingJump: true);
            Assert.Equal(reinstall, actor.IsActive);
            Assert.False(actor.FrameRequest.IsRequestingJump);
            Assert.Equal(Vector3d.Zero, actor.FrameRequest.Direction);
            if (reinstall)
            {
                actor.Simulate();
                actor.LateSimulate();
                Assert.Equal(FixedQuaternion.Identity, actor.Rotation);
            }
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void ManualInputCannotOverwriteAFramePreparedByTheStopCallback()
    {
        var (start, _, end) = PublishGraphLine(1);
        var actor = new TestNavigator();
        var profile = PathTestFactory.DefaultNavigationProfile;
        actor.Activate(TestWorld.Context, Flat(start.Y), start + Vector3d.Up * profile.Shape.RootToFootOffsetY, profile);
        try
        {
            actor.ApplyGuidedTrekRequest(CreateSurfaceQuery(start, end, profile));
            actor.Steering!.Events.OnStopMove += actor.Simulate;
            actor.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast, isRequestingJump: true);
            Assert.True(actor.HasPreparedFrame);
            Assert.False(actor.FrameRequest.IsRequestingJump);
            actor.LateSimulate();
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void MotorlessReplacementCanPublishOnlyOnceInsideItsOwnCommit()
    {
        var (start, _, _) = PublishGraphLine(1);
        var original = PathTestFactory.DefaultNavigationProfile;
        var replacement = new NavigationAgentProfile(original.Shape, Fixed64.Half, Fixed64.One,
            original.AllowedMedia, original.Capabilities);
        var actor = new ReusableNavigator();
        actor.Activate(TestWorld.Context, Flat(start.Y), start + Vector3d.Up * original.Shape.RootToFootOffsetY,
            original, modules: NavigatorModules.Turning);
        Action? late = null;
        try
        {
            actor.OnReplacement = publish =>
            {
                late = publish;
                Assert.Throws<InvalidOperationException>(actor.Simulate);
                Assert.Throws<InvalidOperationException>(actor.Reset);
                Assert.Throws<InvalidOperationException>(() => actor.Initialize(Flat()));
                Assert.Equal(NavigationProfileReplacementStatus.UnsafeLifecycle, actor.TryReplaceNavigationProfile(replacement));
            };
            Assert.Throws<InvalidOperationException>(() => actor.TryReplaceNavigationProfile(replacement));
            Assert.Equal(original, actor.NavigationProfile);
            actor.Initialize(Flat(start.Y), NavigatorModules.Steering);
            Assert.Throws<InvalidOperationException>(late!);
            Assert.Equal(original, actor.NavigationProfile);

            actor.OnReplacement = publish =>
            {
                publish();
                Assert.Equal(replacement, actor.NavigationProfile);
                Assert.Throws<InvalidOperationException>(publish);
                Assert.Throws<InvalidOperationException>(late!);
                actor.OnReplacement = next => next();
                Assert.Equal(NavigationProfileReplacementStatus.UnsafeLifecycle, actor.TryReplaceNavigationProfile(original));
                Assert.Throws<InvalidOperationException>(actor.Simulate);
                Assert.Throws<InvalidOperationException>(actor.Reset);
            };
            Assert.Equal(NavigationProfileReplacementStatus.Applied, actor.TryReplaceNavigationProfile(replacement));
            Assert.Equal(replacement, actor.NavigationProfile);
            Assert.Equal(NavigationProfileReplacementStatus.Applied, actor.TryReplaceNavigationProfile(original));
            actor.Simulate();
            actor.LateSimulate();
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void FailedActivationReturnsTheReservationBeforeRetry()
    {
        var actor = new ReusableNavigator { FailCreation = true };
        var id = new Guid("40000000-0000-0000-0000-000000000001");
        void Activate() => actor.Activate(TestWorld.Context, new TrekCondition(), default,
            PathTestFactory.DefaultNavigationProfile, globalId: id);
        Assert.Throws<ArgumentException>(Activate);
        actor.FailCreation = false;
        Activate();
        Assert.Equal(id, actor.GlobalId);
        actor.Reset();
    }

    private sealed class ReusableNavigator : Navigator
    {
        public LocomotionProfile Profile { get; } = LocomotionProfile.CreateCoreOnly();
        public bool FailCreation { get; set; }
        public Action<Action>? OnReplacement { get; set; }
        public int ZeroTravelCalls { get; private set; }

        public override void AddLocomotionDisplacement(Vector3d displacement)
        {
            if (displacement == default)
                ZeroTravelCalls++;
            base.AddLocomotionDisplacement(displacement);
        }

        protected override bool TryCommitPhysicalProfileReplacement(NavigationAgentProfile replacement,
            Vector3d replacementRootPosition, Action publishNavigationState, out Exception? notificationException)
        {
            OnReplacement!(publishNavigationState);
            notificationException = null;
            return true;
        }

        public override void CheckTrekCondition() { }
        protected override LocomotionProfile CreateLocomotionProfile() => FailCreation ? throw new ArgumentException() : Profile;
    }

    [Theory]
    [InlineData(NavigatorModules.Steering)]
    [InlineData(NavigatorModules.Motor)]
    public void PartialSelectionSupportsReplacingTheNavigationProfile(NavigatorModules modules)
    {
        var (start, _, end) = PublishGraphLine(1);
        var profile = PathTestFactory.DefaultNavigationProfile;
        var replacement = new NavigationAgentProfile(profile.Shape, Fixed64.Half, Fixed64.One,
            profile.AllowedMedia, profile.Capabilities);
        var actor = new TestNavigator();
        actor.Activate(TestWorld.Context, Flat(start.Y), start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile, modules: modules);
        try
        {
            if (actor.Steering != null)
                actor.ApplyGuidedTrekRequest(CreateSurfaceQuery(start, end, profile));
            actor.OnCheckCondition = () =>
                Assert.Equal(NavigationProfileReplacementStatus.UnsafeLifecycle, actor.TryReplaceNavigationProfile(replacement));
            actor.Simulate();
            actor.AcceptPosition(actor.Position);
            Assert.Equal(NavigationProfileReplacementStatus.Applied, actor.TryReplaceNavigationProfile(replacement));
            Assert.Equal(replacement, actor.NavigationProfile);
            Assert.Equal(start, actor.FootPosition);
            if (actor.Steering != null)
                Assert.Equal(replacement, actor.Steering.CurrentQuery!.Value.Agent);
        }
        finally { actor.Reset(); }
    }

    private static TrekCondition Flat(Fixed64 height = default) => new()
    {
        Medium = TraversalMedium.Solid,
        SurfaceLevel = height,
        GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
    };
}
