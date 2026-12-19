using System.Collections.Generic;
using FixedMathSharp;
using GridForge.Grids;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Replays accepted planar motion across module and navigation boundaries.</content>
public sealed partial class Navigator2DSupportTests
{
    public static TheoryData<PathAlgorithm, bool, bool, bool> JourneyCases()
    {
        var cases = new TheoryData<PathAlgorithm, bool, bool, bool>();
        foreach (var algorithm in new[] { PathAlgorithm.AStar, PathAlgorithm.FlowField })
        {
            foreach (bool scheduled in new[] { false, true })
            {
                // Run the uninterrupted baseline only once per route, independent of transport.
                cases.Add(algorithm, scheduled, false, false);
                cases.Add(algorithm, scheduled, true, false);
#if !TRAILBLAZER_DISABLE_MEMORYPACK
                cases.Add(algorithm, scheduled, true, true);
#endif
            }
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(JourneyCases))]
    public void CarrierSwimAndBlockedMantleReplayWithAndWithoutNavigation(
        PathAlgorithm algorithm, bool scheduled, bool restore, bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        world.Forces.GravityForce = (Fixed64)16;
        var expected = CrossPool(world, null, memoryPack, restore: false);
        if (restore)
            Assert.Equal(expected, CrossPool(world, null, memoryPack, restore: true));

        using var context = GuidedScene(MediaMap(NavigationMode2D.SideView, TraversalMedium.Liquid));
        using var host = MediaHost(context, NavigationMode2D.SideView,
            capabilities: TraversalCapability.Climb | TraversalCapability.Swim);
        Assert.Equal(expected, CrossPool(context, host, memoryPack, restore));
        Assert.Equal(GuidedAddress(0), host.LastCommittedCell!.Value.Address);
        FinishVolumeJourney(context, host, algorithm, scheduled, memoryPack, restore);
    }

    [Theory]
    [MemberData(nameof(JourneyCases))]
    public void TopDownFlightJourneyRenewsBlockedHandoff(
        PathAlgorithm algorithm, bool scheduled, bool restore, bool memoryPack)
    {
        using var context = GuidedScene(MediaMap(NavigationMode2D.TopDown, TraversalMedium.Gas));
        using var host = MediaHost(context, NavigationMode2D.TopDown);
        FinishVolumeJourney(context, host, algorithm, scheduled, memoryPack, restore);
    }

    private static void FinishVolumeJourney(TrailblazerWorldContext context, Host host, PathAlgorithm algorithm,
        bool scheduled, bool memoryPack, bool restore)
    {
        bool flying = host.NavigationProfile.Mode == NavigationMode2D.TopDown;
        var medium = flying ? TraversalMedium.Gas : TraversalMedium.Liquid;
        var home = GuidedAddress(0);
        var target = new NavigationPose2D(Vector2d.Right, default);
        var source = flying ? new NavigationMotionResult2D(default, NavigationSupportStatus.NotApplicable)
            : new NavigationMotionResult2D(default, NavigationSupportStatus.Found, Ground);
        host.Result = source;
        host.RefreshSupport();
        if (scheduled)
            host.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        Assert.Equal(scheduled ? NavigationGuideStatus.Pending : NavigationGuideStatus.Success,
            RequestMediaRoute(host, home, UpperVolume, medium, algorithm));

        // The host rejected the first crossing. Save on the departure anchor, never in mid-air.
        var original = AwaitEntry();
        Cross(original, source);
        Assert.Equal(NavigationGuideStatus.InvalidEnd, host.CompletePendingTransition(original, canFly: flying));
        Assert.Equal(TraversalMedium.Solid, host.CurrentMedium);
        if (restore)
        {
            SerializationUtility.PopulateRecord(host, SerializationUtility.SerializeRecord(host, memoryPack), memoryPack);
            Assert.Null(host.PendingTransition);
            Assert.Equal(NavigationGuideStatus.Stale, host.PrepareActionFrameMotion(original, target));
            host.RefreshSupport();
        }
        var action = AwaitEntry();
        Assert.Equal(!restore, action.Matches(original));
        if (restore)
            Assert.Equal(NavigationGuideStatus.Stale, host.CompletePendingTransition(original, canFly: true));

        var events = new List<string>();
        host.CommittedCellChanged += cell => events.Add(cell!.Value.Medium.ToString());
        host.Motor.Events.OnStartFlight = () => events.Add("fly");
        host.Motor.Events.OnStartSwim = () => events.Add("swim");
        Cross(action, Sample(target, admitted: false));
        Assert.Equal(NavigationGuideStatus.InvalidEnd, host.CompletePendingTransition(action, canFly: false));
        host.Result = Sample(target, admitted: true);
        host.RefreshSupport();
        Assert.Equal(NavigationGuideStatus.Success, host.CompletePendingTransition(action, canFly: flying));
        Assert.Equal(NavigationGuideStatus.Stale, host.CompletePendingTransition(action, canFly: flying));

        // Hold the arrival anchor for one tick, then take four 1/4-unit steps at 16 Hz.
        // A second motor receives explicit directions in a world with no map or guide.
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        world.Forces.GravityForce = (Fixed64)16;
        var direct = new NavMotor2D(world, host.NavigationProfile.Mode, host.Result,
            host.Motor.Handler.Profile.CreateForActor(), host.NavigationProfile.Capabilities);
        for (int i = 0; i <= 4; i++)
        {
            Assert.False(host.HasArrived);
            world.Simulate();
            var direction = i == 0 ? Vector2d.Zero : Vector2d.Forward;
            var intent = flying ? default(TrekRequest2D).WithFlight(direction, true)
                : default(TrekRequest2D).WithSwim(direction);
            var request = direct.PrepareFrameMotion(intent);
            context.Simulate();
            host.PrepareFrameMotion(default(TrekRequest2D).WithFlightPermission(flying));
            var pose = host.Request.Target;
            Assert.Equal(Vector2d.Right + Vector2d.Forward * (Fixed64)i * Fixed64.Quarter, pose.Center);
            Assert.Equal(request.Target, pose);
            host.Result = Sample(pose, admitted: true);
            direct.CommitFrameMotion(host.Result);
            world.LateSimulate();
            var prior = host.Pose.Center;
            host.CommitFrameMotion();
            context.LateSimulate();
            Assert.Equal(pose, host.Pose);
            Assert.Equal(direct.Velocity, host.Velocity);
            Assert.Equal(direct.CurrentState.PreviousState, host.Motor.CurrentState.PreviousState);
            Assert.Equal(direct.CurrentState.ToTrekCondition(), host.Motor.CurrentState.ToTrekCondition());
            Assert.Equal((pose.Center - prior) * (Fixed64)16, host.Velocity);
            Assert.Equal(host.LastCommittedCell!.Value.Address.Index,
                Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, host)).VoxelIndex);
        }
        Assert.True(host.HasArrived);
        Assert.Equal(UpperVolume, host.LastCommittedCell!.Value.Address);
        Assert.Equal(Vector2d.Right + Vector2d.Forward, host.Pose.Center);
        Assert.Equal(new[] { "Solid", medium.ToString(), flying ? "fly" : "swim", medium.ToString() }, events);
        Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);

        NavigationTransitionInstruction2D AwaitEntry()
        {
            for (int i = 0; i < 128 && !host.PendingTransition.HasValue; i++)
            {
                context.Simulate();
                host.PrepareFrameMotion();
                Assert.Equal(source.Accepted, host.Request.Target);
                host.CommitFrameMotion();
                context.LateSimulate();
            }
            var entry = host.PendingTransition!.Value;
            Assert.Equal(home, entry.SourceAddress);
            Assert.Equal(target.Center, entry.DestinationPosition);
            return entry;
        }

        void Cross(NavigationTransitionInstruction2D entry, NavigationMotionResult2D result)
        {
            context.Simulate();
            Assert.Equal(NavigationGuideStatus.Success, host.PrepareActionFrameMotion(entry, target));
            host.Result = result;
            host.CommitFrameMotion();
            context.LateSimulate();
            Assert.Equal(result.Accepted, host.Pose);
        }

        NavigationMotionResult2D Sample(NavigationPose2D pose, bool admitted) =>
            flying ? new(pose, NavigationSupportStatus.NotApplicable)
            : new(pose, NavigationSupportStatus.NoSupport, water: admitted
                ? NavigationWaterContact2D.SideView(Fixed64.Two) : NavigationWaterContact2D.Dry);
    }

    private static List<(NavigationPose2D Target, NavigationPose2D Accepted, Vector2d Velocity,
        TrekCondition2D? Previous, TrekCondition2D Current, string Events)> CrossPool(
        TrailblazerWorldContext context, Host? host, bool memoryPack, bool restore)
    {
        var carrier = new NavigationCarrier2D(7, 11, default, default);
        var start = new NavigationMotionResult2D(default, NavigationSupportStatus.Found,
            new NavigationSupport2D(default, Vector2d.Forward, Fixed64.One, carrier));
        var profile = new LocomotionProfile2D(Settings)
            .WithWater(new WaterLocomotion2D((Fixed64)4, (Fixed64)512, Fixed64.Zero, Fixed64.One));
        if (host != null)
        {
            host.SetLocomotionProfile(profile);
            host.CarrierPose = new NavigationPose2D(Vector2d.Right, default);
            host.Result = start;
            host.RefreshSupport();
        }
        var motor = host?.Motor ?? new NavMotor2D(context, NavigationMode2D.SideView, start, profile,
            TraversalCapability.Climb | TraversalCapability.Swim);
        var trace = new List<(NavigationPose2D, NavigationPose2D, Vector2d, TrekCondition2D?, TrekCondition2D, string)>();
        var events = new List<string>();
        motor.Events.OnStartSwim = () => events.Add("swim");
        motor.Events.OnStopSwim = () => events.Add("dry");
        motor.Events.OnStartClimb = _ => events.Add("grab");
        motor.Events.OnStartMantle = () => events.Add("mantle");
        motor.Events.OnStopClimb = () => events.Add("exit");
        motor.Events.OnClimbSlip = () => Assert.Fail("A rejected step along a valid grip must keep the grip.");

        // One unit of carry at 16 Hz, then two 1/4-unit strokes back toward the ledge.
        var swim = default(TrekRequest2D).WithSwim(-Vector2d.Right);
        Travel(default, Fixed64.One, wet: true, carry: Vector2d.Right);
        Travel(swim, Fixed64.One - Fixed64.Quarter, wet: true);
        Travel(swim, Fixed64.Half);
        var climb = new ClimbLocomotion2D((Fixed64)4, (Fixed64)128, validateActiveMantleWithHost: true);
        if (host == null)
            motor.SetLocomotionProfile(profile.WithClimb(climb));
        else
            host.SetLocomotionProfile(profile.WithClimb(climb));
        climb.ClimbResolver = Ledge();
        var up = default(TrekRequest2D).WithClimb(Fixed64.One);
        Travel(up, Fixed64.Half);
        Travel(up, Fixed64.Quarter, blocked: true);
        Assert.True(climb.IsMantling);
        Assert.Equal(Vector2d.Right * Fixed64.Half, motor.Pose.Center);
        if (restore)
        {
            if (host == null)
            {
                SerializationUtility.PopulateRecord(motor, SerializationUtility.SerializeRecord(motor, memoryPack), memoryPack);
                motor.RefreshSupport(DryAir(motor.Pose));
            }
            else
            {
                SerializationUtility.PopulateRecord(host, SerializationUtility.SerializeRecord(host, memoryPack), memoryPack);
                host.Result = DryAir(motor.Pose);
                host.RefreshSupport();
            }
            motor.Handler.Climb!.ClimbResolver = Ledge();
        }
        Travel(up, Fixed64.Quarter);
        Travel(up, Fixed64.Zero, landing: true);
        Assert.True(motor.IsGrounded);
        Assert.False(motor.Handler.Climb!.IsClimbing);
        Assert.Equal(new[] { "swim", "dry", "grab", "mantle", "exit" }, events);
        return trace;

        static LedgeProbe Ledge() => new() { Top = Vector2d.Right * Fixed64.Half, Exit = Vector2d.Zero };
        static NavigationMotionResult2D DryAir(NavigationPose2D pose) =>
            new(pose, NavigationSupportStatus.NoSupport, water: NavigationWaterContact2D.Dry);

        void Travel(TrekRequest2D input, Fixed64 x, bool wet = false, Vector2d carry = default,
            bool blocked = false, bool landing = false)
        {
            context.Simulate();
            var previous = motor.Pose;
            host?.PrepareFrameMotion(input);
            var target = host?.Request.Target ?? motor.PrepareFrameMotion(input, carry).Target;
            Assert.Equal(Vector2d.Right * x, target.Center);
            var accepted = blocked ? previous : target;
            var result = landing ? new NavigationMotionResult2D(accepted, NavigationSupportStatus.Found, Ground)
                : wet ? new NavigationMotionResult2D(accepted, NavigationSupportStatus.NoSupport,
                    water: NavigationWaterContact2D.SideView(Fixed64.One))
                : DryAir(accepted);
            if (host == null)
                motor.CommitFrameMotion(result);
            else
            {
                host.Result = result;
                host.CommitFrameMotion();
                Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, host));
            }
            context.LateSimulate();
            Assert.Equal(accepted, motor.Pose);
            Assert.Equal((accepted.Center - previous.Center) * (Fixed64)16, motor.Velocity);
            trace.Add((target, motor.Pose, motor.Velocity, motor.CurrentState.PreviousState,
                motor.CurrentState.ToTrekCondition(), string.Join(",", events)));
        }
    }
}
