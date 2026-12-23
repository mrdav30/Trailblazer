using System;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Composition;

/// <summary>Drives a public steering, motor and turning session alongside the same integrated route.</summary>
public sealed class PlanarRouteTests
{
    private static readonly NavigationAreaPolicyKey Ground = new("ground", 1);
    private static readonly Guid Actor = Guid.Parse("901356be-a268-467a-a1e8-aa04a7660818");
    private static readonly NavigationWorkBudget Budget = new(8192, 128, 128, 512, 512, 128, 128, 128, 1024, 4096, 0);
    private static readonly NavigationCellAddress Goal = new("route", new VoxelIndex(1, 1, 1));
    private static readonly NavigationAgentProfile2D Side = new(NavigationMode2D.SideView, Fixed64.Quarter,
        Fixed64.Half, Fixed64.Quarter, Fixed64.Half, Fixed64.Half, TraversalMedia.Solid, TraversalCapability.Jump);
    private static readonly NavigationAgentProfile2D Top = new(NavigationMode2D.TopDown, Fixed64.Quarter,
        default, default, default, default, TraversalMedia.Solid, TraversalCapability.None);

    [Theory]
    [InlineData(NavigationMode2D.TopDown, false)]
    [InlineData(NavigationMode2D.SideView, false)]
    [InlineData(NavigationMode2D.TopDown, true)]
    [InlineData(NavigationMode2D.SideView, true)]
    public void GuidedRoute_HoldClipRetryAndShortFinalStep(NavigationMode2D mode, bool changePace)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        Publish(world, mode);
        bool side = mode == NavigationMode2D.SideView;
        var body = side ? Side : Top;
        var speeds = new TrekSpeeds(Fixed64.Two, (Fixed64)3, (Fixed64)8);
        var settings = side ? NavigationMotorSettings2D.SideViewWithSpeeds(speeds, (Fixed64)4)
            : NavigationMotorSettings2D.TopDownWithSpeeds(speeds);
        var profile = new LocomotionProfile2D(settings).WithMove(
            new MoveLocomotion2D((Fixed64)64, (Fixed64)64, maxGroundBraking: (Fixed64)16));
        var initial = At(default, side);
        using var steering = new NavSteering2D(world, "route", Actor, initial, body);
        var motor = new NavMotor2D(world, mode, initial, profile, body.Capabilities, body.MinimumSupportNormalDot);
        var turn = new NavTurning2D(world, mode, body.Radius);
        using var host = new Host(world, body, profile.CreateForActor()) { Result = initial };
        host.RefreshSupport();
        var source = new NavigationCellAddress("route", new VoxelIndex(0, 1, 1));
        Assert.Equal(NavigationGuideStatus.Success, side
            ? steering.ApplySideViewGuidedTrekRequest(source, Goal, Ground, PathAlgorithm.AStar, Budget)
            : steering.ApplyGuidedTrekRequest(Goal, Ground, PathAlgorithm.AStar, Budget));
        Assert.Equal(NavigationGuideStatus.Success, side
            ? host.ApplySideViewGuidedTrekRequest(source, Goal, Ground, PathAlgorithm.AStar, Budget)
            : host.ApplyGuidedTrekRequest(Goal, Ground, PathAlgorithm.AStar, Budget));
        AimLeft(turn, side);
        var installedTurn = host.Turning!;
        AimLeft(installedTurn, side);
        int samples = 0;
        TrekSpeed HoldAtCorner(Vector2d heading, TrekSpeed requested)
        {
            Assert.Equal(Vector2d.Right, heading);
            Assert.Equal(TrekSpeed.Fast, requested);
            samples++;
            return TrekSpeed.Stationary;
        }

        // Distances in sixteenths. Clip the first step to 1. Fast accelerates to 5 then 8.
        // The custom Moderate cap limits the retry to 3, so Fast can reach only 7 next.
        int[] positions = changePace ? [0, 0, 2, 4, 11, 16, 16] : [0, 0, 4, 6, 14, 16, 16];
        for (int frame = 0; frame < positions.Length; frame++)
        {
            world.Simulate();
            turn.CanTurn = installedTurn.CanTurn = frame != 0;
            Vector2d? aim = frame < 2 ? null : -Vector2d.Right;
            var rate = frame switch
            {
                0 or 6 => TrekSpeed.Stationary,
                2 when changePace => TrekSpeed.Slow,
                3 when changePace => TrekSpeed.Moderate,
                _ => TrekSpeed.Fast
            };
            Func<Vector2d, TrekSpeed, TrekSpeed>? selectRate = frame == 1 ? HoldAtCorner : null;
            host.SelectGuidedSpeed = selectRate;
            host.Simulate(new TrekRequest2D(null, false, aim).WithSpeed(rate));

            var target = PlanarMovement.Simulate(motor, steering, rate, selectGuidedSpeed: selectRate).Target;
            Assert.Equal(frame == 0 ? 0 : 2, samples);
            var rotation = side ? default : turn.Simulate(motor.Pose.RotationRadians, aim);
            var sign = side ? turn.Simulate(motor.Facing, aim) : default;
            Assert.Equal(Right(positions[frame]), host.Target.Center);
            Assert.Equal(host.Target.RotationRadians, rotation);
            Assert.Equal(host.Target.Center, target.Center);
            Assert.Equal(host.Steering!.PreparedHeading, steering.PreparedHeading);
            Assert.Equal(steering.PreparedHeading, motor.PreparedTravelHeading);
            if (frame is >= 1 and <= 5)
                Assert.Equal(Vector2d.Right - motor.Pose.Center, steering.PreparedHeading);

            var accepted = new NavigationPose2D(frame == 2 ? Right(1) : target.Center, rotation);
            host.Result = At(accepted, side);
            if (side)
            {
                turn.LateSimulate(sign);
                motor.LateSimulate(host.Result, sign);
            }
            else
            {
                turn.LateSimulate(rotation);
                motor.LateSimulate(host.Result);
            }
            steering.LateSimulate(host.Result);
            host.LateSimulate();
            world.LateSimulate();
            Assert.Equal(host.Pose, motor.Pose);
            Assert.Equal(host.Pose, steering.Pose);
            Assert.Equal(host.Velocity, motor.Velocity);
            Assert.Equal(host.Motor!.Handler.MoveVelocity, motor.Handler.MoveVelocity);
            Assert.Equal(host.Facing, motor.Facing);
            Assert.Equal(frame == 0, turn.HasPendingTurn);
            Assert.Equal(installedTurn.HasPendingTurn, turn.HasPendingTurn);
            Assert.Equal(installedTurn.TargetReached, turn.TargetReached);
            Assert.Equal(host.LastStepOutcome, steering.LastStepOutcome);
            if (frame == 2)
                Assert.Equal(NavigationStepOutcome.Clipped, steering.LastStepOutcome);
            Assert.Equal(host.GuidanceStatus, steering.GuidanceStatus);
            Assert.Equal(frame >= 5, host.HasArrived);
            Assert.Equal(host.HasArrived, steering.HasArrived);
        }
    }

    [Fact]
    public void Simulate_MismatchedOrInstalledPeersLeaveFrameAvailable_AbortSpendsIt()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        using var other = TrailblazerWorldContext.CreateOwned();
        Publish(world, Side.Mode);
        var initial = At(default, true);
        using var steering = new NavSteering2D(world, "route", Actor, initial, Side);
        var motor = new NavMotor2D(world, Side.Mode, initial);
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.SideView(Fixed64.One, Fixed64.One));
        using var host = new Host(world, Side, profile);

        world.Simulate();
        other.Simulate();
        var differentBody = new NavMotor2D(world, Side.Mode, initial, minimumSupportNormalDot: Fixed64.One);
        var displaced = new NavMotor2D(world, Side.Mode, At(new NavigationPose2D(Vector2d.Right, default), true));
        var foreign = new NavMotor2D(other, Side.Mode, initial);
        Assert.Throws<ArgumentException>(() => PlanarMovement.Simulate(differentBody, steering));
        Assert.Throws<ArgumentException>(() => PlanarMovement.Simulate(displaced, steering));
        Assert.Throws<ArgumentException>(() => PlanarMovement.Simulate(foreign, steering));
        Assert.Throws<InvalidOperationException>(() => PlanarMovement.Simulate(host.Motor!, steering));
        Assert.Throws<InvalidOperationException>(() => PlanarMovement.Simulate(motor, host.Steering!));

        PlanarMovement.Simulate(motor, steering);
        Assert.True(motor.HasPreparedMotion);
        Assert.True(steering.HasPreparedStep);
        steering.AbortStep();
        motor.AbortFrameMotion();
        Assert.Throws<InvalidOperationException>(() => PlanarMovement.Simulate(motor, steering));
        Assert.False(steering.HasPreparedStep);
        Assert.False(motor.HasPreparedMotion);
        other.LateSimulate();
        world.LateSimulate();
    }

    [Fact]
    public void Simulate_RateSelectorCannotMutateEitherPeer_FailedSelectionRetriesNextFrame()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        Publish(world, Top.Mode);
        var initial = At(default, false);
        using var steering = new NavSteering2D(world, "route", Actor, initial, Top);
        var motor = new NavMotor2D(world, Top.Mode, initial, capabilities: Top.Capabilities);
        Assert.Equal(NavigationGuideStatus.Success, steering.ApplyGuidedTrekRequest(Goal, Ground, PathAlgorithm.AStar, Budget));
        world.Simulate();
        PlanarMovement.Simulate(motor, steering, TrekSpeed.Stationary);
        steering.LateSimulate(initial);
        motor.LateSimulate(initial);
        world.LateSimulate();

        world.Simulate();
        Assert.Throws<ArgumentException>(() => PlanarMovement.Simulate(motor, steering, selectGuidedSpeed: (_, _) =>
        {
            Assert.Throws<InvalidOperationException>(() => motor.RefreshSupport(initial));
            Assert.Throws<InvalidOperationException>(() => steering.LateSimulate(initial));
            Assert.Throws<InvalidOperationException>(steering.AbortStep);
            Assert.Throws<InvalidOperationException>(steering.Dispose);
            return TrekSpeed.FromUnitsPerSecond(-Fixed64.One);
        }));
        Assert.False(steering.HasPreparedStep);
        Assert.False(motor.HasPreparedMotion);
        world.LateSimulate();

        world.Simulate();
        var next = PlanarMovement.Simulate(motor, steering);
        Assert.Equal(Right(1), next.Target.Center);
        var accepted = At(next.Target, false);
        steering.LateSimulate(accepted);
        motor.LateSimulate(accepted);
        world.LateSimulate();
    }

    [Fact]
    public void Simulate_MotorLosesSupportAfterAcquisition_FallThenRetryFromLanding()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        Publish(world, Side.Mode);
        var initial = At(default, true);
        using var steering = new NavSteering2D(world, "route", Actor, initial, Side);
        var motor = new NavMotor2D(world, Side.Mode, initial);
        var source = new NavigationCellAddress("route", new VoxelIndex(0, 1, 1));
        Assert.Equal(NavigationGuideStatus.Success,
            steering.ApplySideViewGuidedTrekRequest(source, Goal, Ground, PathAlgorithm.AStar, Budget));

        // Only the motor sees the missing support. A stale stage would suppress gravity.
        world.Simulate();
        motor.RefreshSupport(new NavigationMotionResult2D(default, NavigationSupportStatus.NoSupport));
        var falling = PlanarMovement.Simulate(motor, steering);
        Assert.True(falling.Target.Center.Y < Fixed64.Zero);
        Assert.Equal(Fixed64.Zero, falling.Target.Center.X);
        Assert.Equal(NavigationGuideStatus.InvalidStart, steering.GuidanceStatus);
        steering.LateSimulate(initial);
        motor.LateSimulate(initial);
        world.LateSimulate();

        Assert.Equal(NavigationGuideStatus.Success,
            steering.ApplySideViewGuidedTrekRequest(source, Goal, Ground, PathAlgorithm.AStar, Budget));
        for (int step = 0; step < 2; step++)
        {
            world.Simulate();
            var retry = PlanarMovement.Simulate(motor, steering);
            var accepted = At(retry.Target, true);
            steering.LateSimulate(accepted);
            motor.LateSimulate(accepted);
            world.LateSimulate();
        }
        Assert.True(motor.Pose.Center.X > Fixed64.Zero);
        Assert.True(motor.IsGrounded);
    }

    [Fact]
    public void Simulate_CarryOverflowLeavesNeitherPeerPending_RetriesNextFrame()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        Publish(world, Side.Mode);
        var carrier = new NavigationCarrier2D(1, 1, default, default);
        var support = new NavigationSupport2D(Vector2d.Right - Vector2d.Forward * Fixed64.Half,
            Vector2d.Forward, Fixed64.One, carrier);
        var initial = new NavigationMotionResult2D(new NavigationPose2D(Vector2d.Right, default),
            NavigationSupportStatus.Found, support);
        using var steering = new NavSteering2D(world, "route", Actor, initial, Side);
        var motor = new NavMotor2D(world, Side.Mode, initial);
        world.Simulate();
        Assert.Throws<OverflowException>(() => PlanarMovement.Simulate(motor, steering,
            carrierDisplacement: new Vector2d(Fixed64.MaxValue, default)));
        Assert.False(steering.HasPreparedStep);
        Assert.False(motor.HasPreparedMotion);
        world.LateSimulate();

        world.Simulate();
        var request = PlanarMovement.Simulate(motor, steering, carrierDisplacement: -Right(2));
        Assert.Equal(Right(14), request.Target.Center);
        var accepted = At(request.Target, true);
        steering.LateSimulate(accepted);
        motor.LateSimulate(accepted);
        Assert.Equal(NavigationStepOutcome.Accepted, steering.LastStepOutcome);
        Assert.Equal(motor.Pose, steering.Pose);
        world.LateSimulate();
    }

    [Fact]
    public void Simulate_PassiveWaterSuspendsAndResumesSolidGuide()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        Publish(world, Top.Mode);
        var initial = At(default, false);
        using var steering = new NavSteering2D(world, "route", Actor, initial, Top);
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.TopDown((Fixed64)8)).WithWater();
        var motor = new NavMotor2D(world, Top.Mode, initial, profile, Top.Capabilities);
        Assert.Equal(NavigationGuideStatus.Success, steering.ApplyGuidedTrekRequest(Goal, Ground, PathAlgorithm.AStar, Budget));
        for (int frame = 0; frame < 4; frame++)
        {
            world.Simulate();
            var request = PlanarMovement.Simulate(motor, steering);
            Assert.Equal(Right(frame < 2 ? 0 : (frame - 1) * 8), request.Target.Center);
            var accepted = new NavigationMotionResult2D(request.Target, NavigationSupportStatus.NotApplicable,
                water: frame == 0 ? NavigationWaterContact2D.TopDown() : NavigationWaterContact2D.Dry);
            steering.LateSimulate(accepted);
            motor.LateSimulate(accepted);
            world.LateSimulate();
        }
        Assert.True(steering.HasArrived);
    }

    private static Vector2d Right(int sixteenths) => Vector2d.Right * ((Fixed64)sixteenths / (Fixed64)16);

    private static void AimLeft(NavTurning2D turn, bool side)
    {
        turn.Settings = TurnSettings.Immediate;
        if (side)
            turn.RequestTurnDirection(Vector2d.Right, -Vector2d.Right);
        else
            turn.RequestTurnDirection(Fixed64.Zero, -Vector2d.Right);
    }

    private static NavigationMotionResult2D At(NavigationPose2D pose, bool side) => side
        ? new NavigationMotionResult2D(pose, NavigationSupportStatus.Found,
            new NavigationSupport2D(pose.Center - Vector2d.Forward * Fixed64.Half, Vector2d.Forward, Fixed64.One))
        : new NavigationMotionResult2D(pose, NavigationSupportStatus.NotApplicable);

    private static void Publish(TrailblazerWorldContext world, NavigationMode2D mode)
    {
        world.SetFrameRate(16);
        var grid = new GridConfiguration(new Vector3d(0, 0, -1), new Vector3d(1, 1, 1));
        Assert.True(world.World.TryAddGrid(grid, out _));
        var map = new NavigationMapBuilder("route", grid).SetPlanarLayer(mode, 1, Fixed64.One);
        for (int x = 0; x < 2; x++)
        {
            var cell = new VoxelIndex(x, 1, 1);
            map.AddCell(cell, new NavigationCell(TraversalMedia.Solid, TraversalCapability.None, default,
                Fixed64.Zero, Fixed64.One, Fixed64.Two));
            if (mode == NavigationMode2D.SideView)
            {
                map.AddCell(new VoxelIndex(x, 1, 2), new NavigationCell(TraversalMedia.Gas, TraversalCapability.None,
                    default, Fixed64.Zero, Fixed64.Zero, Fixed64.Zero));
                map.AddPlanarSupport(cell, new((Fixed64)x - Fixed64.Half, -Fixed64.Half),
                    new((Fixed64)x + Fixed64.Half, -Fixed64.Half));
            }
        }
        var policy = new NavigationAreaPolicy(Ground, new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        Assert.True(world.Pathing.Admit(new NavigationAreaPolicyCommitOperation(policy, 1, 1)));
        Assert.True(world.Pathing.Admit(new NavigationMapCommitOperation(new PreparedNavigationMap(map.Build(), 1),
            OverlayReplacementPolicy.Clear, 2, 1)));
        world.Simulate();
        world.LateSimulate();
    }

    private sealed class Host : Navigator2D
    {
        public Host(TrailblazerWorldContext world, NavigationAgentProfile2D body, LocomotionProfile2D profile)
            : base(profile, world, "route", Guid.Parse("20c0091f-0677-4b77-85a4-a77398479c00"), default, body) { }

        public NavigationMotionResult2D Result;
        public NavigationPose2D Target;
        protected override void SubmitMotionTarget(in NavigationMotionRequest2D request) => Target = request.Target;
        protected override NavigationMotionResult2D ReadAcceptedMotion(NavigationMotionRequest2D? request) => Result;
    }
}
