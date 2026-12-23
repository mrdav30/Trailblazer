using System;
using FixedMathSharp;
using GridForge.Grids;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Exercises host rate selection on the heading sampled by the spatial controller.</content>
public partial class NavigatorTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, true)]
    [InlineData(PathAlgorithm.FlowField, false)]
    public void TurnBeforeMovingBrakesAtTheCornerBeforeTakingTheNextLeg(PathAlgorithm algorithm, bool powered)
    {
        TestWorld.Setup(CreateSettings(TrailblazerWorldContextSettings.Default.GuideSampleBudget, navigationAreaCount: 2));
        var context = TestWorld.Context;
        context.SetFrameRate(16);
        var (start, end, _) = PublishOverlayBackedGraph(context);
        var corner = start + Vector3d.Forward;
        var profile = PathTestFactory.DefaultNavigationProfile;
        var modules = powered ? NavigatorModules.All : NavigatorModules.Steering | NavigatorModules.Turning;
        var actor = new TestNavigator();
        actor.Activate(context, Flat(start.Y), start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile, modules: modules);
        try
        {
            actor.ConstrainTestMotionToSurface(start.Y);
            actor.Turning!.Settings = TurnSettings.Immediate;
            actor.Steering!.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
            // Require the corner itself and allow full speed up to the last quarter-unit step.
            actor.Steering.WaypointTolerance = Fixed64.Zero;
            actor.Steering.BrakingPower = (Fixed64)32;
            int decisions = 0;
            bool MayMove(Vector3d heading)
            {
                decisions++;
                Assert.Equal(actor.FootPosition.Z < corner.Z ? Vector3d.Forward : Vector3d.Right, heading);
                return NavTurning.IsAligned(actor.Forward, heading, (Fixed64)5);
            }

            if (powered)
            {
                var move = actor.Motor!.Handler.Move;
                move.MaxGroundAcceleration = (Fixed64)512;
                move.Speeds = TrekSpeeds.FromMaximum((Fixed64)4);
                move.MaxSidewaysSpeed = (Fixed64)4;
                actor.SelectGuidedRate = (heading, rate) =>
                {
                    Assert.Equal(TrekRate.Fast, rate);
                    return MayMove(heading) ? rate : TrekRate.Stationary;
                };
            }
            else
                actor.SelectHostDisplacement = suggested =>
                    suggested != default && MayMove(actor.Steering.TargetDirection) ? suggested : default;

            context.Simulate();
            actor.ApplyGuidedTrekRequest(WithRayBudget(CreateSurfaceQuery(start, end, profile, algorithm, "navigator-overlay-restore")),
                TrekRate.Fast);
            // Aim independently while waiting. A manual trek would cancel the route.
            actor.FaceMovement = false;
            actor.Turning.RetargetTurnDirection(actor.Forward, Vector3d.Left);
            actor.Simulate();
            actor.LateSimulate();
            context.LateSimulate();
            Assert.Equal(start, actor.FootPosition);
            Assert.True(NavTurning.IsAligned(actor.Forward, Vector3d.Left));
            Assert.Equal(0, decisions);
            actor.FaceMovement = true;
            for (int i = 0; i < 128 && decisions == 0; i++)
                Advance(start);
            Assert.Equal(NavigationGuideStatus.Success, actor.Steering.LastAcquisitionStatus);
            Assert.Equal(1, decisions);
            Assert.True(NavTurning.IsAligned(actor.Forward, Vector3d.Forward));
            for (int i = 1; i <= 4; i++)
                Advance(start + Vector3d.Forward * (Fixed64.Quarter * i));

            Advance(corner, rejectTurn: true);
            Assert.True(NavTurning.IsAligned(actor.Forward, Vector3d.Forward));
            Advance(corner);
            Assert.True(NavTurning.IsAligned(actor.Forward, Vector3d.Right));
            Advance(corner + Vector3d.Right * Fixed64.Quarter);
            Assert.Equal(8, decisions);
            Assert.True(actor.IsGuided);
        }
        finally { actor.Reset(); }

        void Advance(Vector3d expected, bool rejectTurn = false)
        {
            context.Simulate();
            var previous = actor.FootPosition;
            if (powered)
                actor.Simulate();
            else
                actor.Simulate(Fixed64.Quarter);
            Assert.Equal(expected.X, actor.RequestedFramePosition.X);
            Assert.Equal(expected.Z, actor.RequestedFramePosition.Z);
            if (rejectTurn)
                actor.AcceptRotation(actor.Rotation);
            else
                actor.LateSimulate();
            context.LateSimulate();
            Assert.Equal(expected, actor.FootPosition);
            Assert.Equal((expected - previous) * (Fixed64)16, actor.Velocity);
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void GuidedRateRestoreUsesTheShellPolicyAndOriginalTrekRate(bool memoryPack)
    {
        var context = TestWorld.Context;
        var (start, _, end) = PublishGraphLine(1);
        var profile = PathTestFactory.DefaultNavigationProfile;
        var actor = new TestNavigator();
        actor.Activate(context, Flat(start.Y), start + Vector3d.Up * profile.Shape.RootToFootOffsetY, profile);
        try
        {
            actor.ConstrainTestMotionToSurface(start.Y);
            actor.ApplyGuidedTrekRequest(CreateSurfaceQuery(start, end, profile), TrekRate.Fast);
            actor.SelectGuidedRate = (_, _) => TrekRate.Stationary;
            context.Simulate();
            actor.Simulate();
            actor.LateSimulate();
            context.LateSimulate();
            Assert.Equal(start, actor.FootPosition);
            var record = SerializationUtility.SerializeRecord(actor, memoryPack);

            TrekRate? observed = null;
            actor.SelectGuidedRate = (_, rate) =>
            {
                observed = rate;
                return rate;
            };
            SerializationUtility.PopulateRecord(actor, record, memoryPack);
            context.Simulate();
            actor.Simulate();
            actor.LateSimulate();
            context.LateSimulate();
            Assert.Equal(TrekRate.Fast, observed);
            Assert.True(actor.FootPosition.X > start.X);
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void GuidedRateCannotLaunchTravelFromACancelledTrek()
    {
        var context = TestWorld.Context;
        var (start, _, end) = PublishGraphLine(1);
        var profile = PathTestFactory.DefaultNavigationProfile;
        var actor = new TestNavigator();
        actor.Activate(context, Flat(start.Y), start + Vector3d.Up * profile.Shape.RootToFootOffsetY, profile);
        try
        {
            actor.ApplyGuidedTrekRequest(CreateSurfaceQuery(start, end, profile), TrekRate.Fast);
            actor.SelectGuidedRate = (_, rate) =>
            {
                actor.Steering!.StopMove();
                return rate;
            };
            context.Simulate();
            Assert.Throws<InvalidOperationException>(actor.Simulate);
            Assert.False(actor.HasPreparedFrame);
            Assert.False(actor.IsGuided);
            context.LateSimulate();

            context.Simulate();
            actor.Simulate();
            Assert.Equal(start.X, actor.RequestedFramePosition.X);
            actor.LateSimulate();
            context.LateSimulate();
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void GuidedRateBindsToOneInstallationAndSurvivesARejectedFrame()
    {
        var context = TestWorld.Context;
        var (start, middle, end) = PublishGraphLine(1);
        var profile = PathTestFactory.DefaultNavigationProfile;
        var actor = new TestNavigator();
        actor.Activate(context, Flat(start.Y), start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile, modules: NavigatorModules.Steering | NavigatorModules.Motor);
        try
        {
            actor.ConstrainTestMotionToSurface(start.Y);
            actor.ApplyGuidedTrekRequest(CreateSurfaceQuery(start, end, profile), TrekRate.Moderate);
            actor.SelectGuidedRate = (heading, requested) =>
            {
                Assert.Equal(Vector3d.Right, heading);
                Assert.Equal(TrekRate.Moderate, requested);
                Assert.Throws<InvalidOperationException>(() => actor.SelectGuidedRate = null);
                Assert.Throws<InvalidOperationException>(() => actor.Steering!.Simulate(actor, out _));
                return (TrekRate)255;
            };
            context.Simulate();
            Assert.Throws<ArgumentException>(actor.Simulate);
            Assert.False(actor.HasPreparedFrame);
            Assert.Equal(start, actor.FootPosition);
            context.LateSimulate();

            actor.SelectGuidedRate = (_, _) => TrekRate.Stationary;
            context.Simulate();
            actor.Simulate();
            Assert.Equal(start.X, actor.RequestedFramePosition.X);
            Assert.Throws<InvalidOperationException>(() => actor.SelectGuidedRate = null);
            actor.AbortFrameMotion();
            context.LateSimulate();

            // A host push still publishes the accepted cell on a zero-speed request.
            var original = Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, actor));
            context.Simulate();
            actor.Simulate();
            actor.AcceptPosition(actor.Position + (middle - start));
            context.LateSimulate();
            Assert.Equal(middle, actor.FootPosition);
            Assert.NotEqual(original, Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, actor)));

            actor.Initialize(Flat(start.Y), NavigatorModules.Motor);
            Assert.Null(actor.SelectGuidedRate);
            Assert.Throws<InvalidOperationException>(() => actor.SelectGuidedRate = (_, rate) => rate);
        }
        finally { actor.Reset(); }
    }
}
