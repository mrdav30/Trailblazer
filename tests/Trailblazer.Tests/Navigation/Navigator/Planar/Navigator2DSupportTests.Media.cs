using System.Collections.Generic;
using System.Linq;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Host admission and accepted movement across authored flight and swimming transitions.</content>
public sealed partial class Navigator2DSupportTests
{
    private static readonly NavigationWorkBudget MediaBudget = new(8192, 128, 128, 512, 512, 128, 128, 128, 1024, 4096, 0);
    private static readonly NavigationCellAddress UpperVolume = new("side", new VoxelIndex(1, 1, 2));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GuidedVolume_GasWaitsForPermissionAndRequiresOnSegmentRegionalArrival(bool deflect)
    {
        using var context = GuidedScene(MediaMap(NavigationMode2D.TopDown, TraversalMedium.Gas));
        using var host = MediaHost(context, NavigationMode2D.TopDown, TraversalMedium.Gas, Vector2d.Right);
        host.Turning.Settings = TurnSettings.Immediate;
        host.ApplyGuidedTrekRequest(UpperVolume, SideViewPolicy, PathAlgorithm.AStar, MediaBudget,
            arrivalRadius: Fixed64.Quarter).Should().Be(NavigationGuideStatus.Success);
        Advance(default);
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Pending);
        host.Pose.Center.Should().Be(Vector2d.Right);
        host.Motor.Handler.Fly!.IsFlying.Should().BeFalse();

        var grant = default(TrekRequest2D).WithFlightPermission(true);
        for (int frame = 0; frame < 8 && host.Pose.Center.Y < Fixed64.Half; frame++)
            Advance(grant);
        host.Pose.Center.Y.Should().Be(Fixed64.Half);
        host.Pose.RotationRadians.Should().Be(Fixed64.HalfPi);
        host.HasArrived.Should().BeFalse();
        var accepted = Vector2d.Right + Vector2d.Forward * Fixed64.FromFraction(3, 4);
        if (deflect)
            accepted += Vector2d.Right * Fixed64.MinIncrement;
        Advance(grant, accepted);
        host.Pose.Center.Should().Be(accepted);
        host.HasArrived.Should().Be(!deflect);
        host.GuidanceStatus.Should().Be(deflect ? NavigationGuideStatus.InvalidStart : NavigationGuideStatus.Success);
        context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);

        void Advance(TrekRequest2D input, Vector2d? acceptedCenter = null)
        {
            context.Simulate();
            host.PrepareFrameMotion(input);
            var acceptedPose = acceptedCenter.HasValue ? new NavigationPose2D(acceptedCenter.Value, default) : host.Request.Target;
            host.Result = new NavigationMotionResult2D(acceptedPose, NavigationSupportStatus.NotApplicable);
            host.CommitFrameMotion();
            context.LateSimulate();
        }
    }

    [Fact]
    public void GuidedVolume_SwimCannotFinishWhenTheAcceptedEndpointIsDry()
    {
        using var context = GuidedScene(MediaMap(NavigationMode2D.SideView, TraversalMedium.Liquid));
        using var host = MediaHost(context, NavigationMode2D.SideView, TraversalMedium.Liquid, Vector2d.Right);
        var wet = NavigationWaterContact2D.SideView(Fixed64.Two);
        host.Result = new NavigationMotionResult2D(host.Pose, NavigationSupportStatus.NoSupport, water: wet);
        host.RefreshSupport();
        host.ApplySideViewGuidedTrekRequest(GuidedAddress(1), UpperVolume, SideViewPolicy, PathAlgorithm.FlowField,
            MediaBudget).Should().Be(NavigationGuideStatus.Success);
        var end = Vector2d.Right + Vector2d.Forward;
        for (int frame = 0; frame < 8 && host.Pose.Center != end; frame++)
        {
            context.Simulate();
            // A rejected manual flight request cannot retire a guided swim as passive water.
            host.PrepareFrameMotion(default(TrekRequest2D).WithFlight(Vector2d.Right, false));
            host.Result = new NavigationMotionResult2D(host.Request.Target, NavigationSupportStatus.NoSupport,
                water: host.Request.Target.Center == end ? NavigationWaterContact2D.Dry : wet);
            host.CommitFrameMotion();
            context.LateSimulate();
        }
        host.Pose.Center.Should().Be(end);
        host.HasArrived.Should().BeFalse();
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Pending);
        host.CurrentMedium.Should().Be(TraversalMedium.Liquid);
        host.Motor.Handler.Water!.IsSwimming.Should().BeFalse();

        host.Result = new NavigationMotionResult2D(host.Pose, NavigationSupportStatus.NoSupport, water: wet);
        host.RefreshSupport();
        context.Simulate();
        host.PrepareFrameMotion();
        host.Request.Target.Center.Should().Be(end);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.HasArrived.Should().BeTrue();
    }

    [Theory]
    [InlineData(NavigationMode2D.SideView, TraversalMedium.Gas, PathAlgorithm.AStar)]
    [InlineData(NavigationMode2D.SideView, TraversalMedium.Liquid, PathAlgorithm.FlowField)]
    [InlineData(NavigationMode2D.TopDown, TraversalMedium.Gas, PathAlgorithm.FlowField)]
    [InlineData(NavigationMode2D.TopDown, TraversalMedium.Liquid, PathAlgorithm.AStar)]
    public void GuidedVolumeRoundTrip_RequiresFreshAdmissionAndAdvancesFromClippedMotion(
        NavigationMode2D mode, TraversalMedium medium, PathAlgorithm algorithm)
    {
        bool side = mode == NavigationMode2D.SideView;
        bool flying = medium == TraversalMedium.Gas;
        var volumeGoal = Vector2d.Right + Vector2d.Forward;
        var home = GuidedAddress(0);
        var entry = GuidedAddress(1);
        using var context = GuidedScene(MediaMap(mode, medium));
        using var host = MediaHost(context, mode);
        var cells = new List<(NavigationCellAddress? Address, TraversalMedium? Medium)>();
        host.CommittedCellChanged += cell => cells.Add((cell?.Address, cell?.Medium));
        var permission = default(TrekRequest2D).WithFlightPermission(flying);
        var wet = side ? NavigationWaterContact2D.SideView(Fixed64.Two) : NavigationWaterContact2D.TopDown(true);
        var contact = flying ? NavigationWaterContact2D.Dry : wet;
        host.Result = Sample(host.Pose, NavigationWaterContact2D.Dry, supported: true);
        host.RefreshSupport();
        host.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        RequestMediaRoute(host, home, UpperVolume, medium, algorithm).Should().Be(NavigationGuideStatus.Pending);
        for (int i = 0; i < 128 && !host.PendingTransition.HasValue; i++)
            Advance();
        var enter = host.PendingTransition!.Value;
        enter.SourceAddress.Should().Be(home);
        enter.DestinationAddress.Should().Be(entry);
        enter.DestinationMedium.Should().Be(medium);
        enter.DestinationPosition.Should().Be(Vector2d.Right);

        // Neither a clipped action nor its exact target without fresh evidence admits the new medium.
        AcceptAction(enter, Vector2d.Right * Fixed64.Quarter, supported: false);
        host.CompletePendingTransition(enter, canFly: true).Should().Be(NavigationGuideStatus.InvalidEnd);
        AcceptAction(enter, enter.DestinationPosition, supported: false);
        host.CompletePendingTransition(enter, canFly: false).Should().Be(NavigationGuideStatus.InvalidEnd);
        host.CurrentMedium.Should().Be(TraversalMedium.Solid);
        host.PendingTransition!.Value.Should().Be(enter);
        cells.Should().NotContain(cell => cell.Medium == medium);

        var prior = host.Motor.CurrentState.PreviousState;
        host.Result = Sample(host.Pose, contact);
        host.RefreshSupport();
        if (!flying)
        {
            Assert.Equal(TraversalMedium.Liquid, host.Motor.CurrentState.Medium);
            Assert.Equal(prior, host.Motor.CurrentState.PreviousState);
            Assert.Equal(TraversalMedium.Solid, host.CurrentMedium);
            Assert.Equal(enter, host.PendingTransition);
        }
        host.CompletePendingTransition(enter, canFly: flying).Should().Be(NavigationGuideStatus.Success);
        host.CurrentMedium.Should().Be(medium);
        host.CompletePendingTransition(enter, canFly: flying).Should().Be(NavigationGuideStatus.Stale);
        host.HasArrived.Should().BeFalse();

        // Accept half of the first positive movement, then resume from the actual accepted pose.
        for (int i = 0; i < 32 && host.Pose.Center == Vector2d.Right; i++)
            Advance(clip: true);
        host.Pose.Center.Should().Be(Vector2d.Right + Vector2d.Forward * Fixed64.FromFraction(1, 8));
        host.Motor.Handler.Fly!.IsFlying.Should().Be(flying);
        host.Motor.Handler.Water!.IsSwimming.Should().Be(!flying);
        host.HasArrived.Should().BeFalse();
        for (int i = 0; i < 32 && !host.HasArrived; i++)
            Advance();
        host.HasArrived.Should().BeTrue();
        host.Pose.Center.Should().Be(Vector2d.Right + Vector2d.Forward);
        host.LastCommittedCell!.Value.Address.Should().Be(UpperVolume);
        host.LastCommittedCell.Value.Medium.Should().Be(medium);
        cells.Should().ContainInOrder((home, TraversalMedium.Solid), (entry, medium), (UpperVolume, medium));

        host.ConfigureAcquisitionMode(NavigationAcquisitionMode.Immediate);
        volumeGoal = Vector2d.Right;
        RequestMediaRoute(host, UpperVolume, home, TraversalMedium.Solid, algorithm).Should().Be(NavigationGuideStatus.Success);
        for (int i = 0; i < 32 && !host.PendingTransition.HasValue; i++)
            Advance();
        var leave = host.PendingTransition!.Value;
        leave.SourceMedium.Should().Be(medium);
        leave.SourcePosition.Should().Be(Vector2d.Right);
        leave.DestinationAddress.Should().Be(home);
        if (flying)
        {
            host.PrepareActionFrameMotion(leave, new NavigationPose2D(leave.DestinationPosition, default))
                .Should().Be(NavigationGuideStatus.InvalidStart);
            host.PendingTransition!.Value.Should().Be(leave);
        }
        if (side)
        {
            AcceptAction(leave, leave.DestinationPosition, supported: false);
            host.CompletePendingTransition(leave).Should().Be(NavigationGuideStatus.InvalidEnd);
            host.CurrentMedium.Should().Be(medium);
        }
        AcceptAction(leave, leave.DestinationPosition, supported: true);
        host.CompletePendingTransition(leave).Should().Be(NavigationGuideStatus.Success);
        host.HasArrived.Should().BeTrue();
        host.CurrentMedium.Should().Be(TraversalMedium.Solid);
        host.PendingTransition.Should().BeNull();
        context.Guides.Scheduler.RetainedRequestCount.Should().Be(0);

        NavigationMotionResult2D Sample(NavigationPose2D pose, NavigationWaterContact2D water, bool supported = false) =>
            !side ? new(pose, NavigationSupportStatus.NotApplicable, water: water)
            : supported ? new(pose, NavigationSupportStatus.Found, Ground, water)
            : new(pose, NavigationSupportStatus.NoSupport, water: water);

        void AcceptAction(NavigationTransitionInstruction2D action, Vector2d accepted, bool supported)
        {
            context.Simulate();
            host.PrepareActionFrameMotion(action, new NavigationPose2D(action.DestinationPosition, Fixed64.Zero),
                canFly: action.SourceMedium == TraversalMedium.Gas)
                .Should().Be(NavigationGuideStatus.Success);
            host.Result = Sample(new NavigationPose2D(accepted, Fixed64.Zero), NavigationWaterContact2D.Dry, supported);
            host.CommitFrameMotion();
            context.LateSimulate();
        }

        void Advance(bool clip = false)
        {
            context.Simulate();
            bool onFloor = host.CurrentMedium == TraversalMedium.Solid;
            host.PrepareFrameMotion(onFloor ? default(TrekRequest2D) : permission);
            var target = host.Request.Target;
            if (!onFloor && target.Center != host.Pose.Center)
                Assert.Equal(volumeGoal - host.Pose.Center, host.Steering.PreparedHeading);
            if (clip)
                target = new NavigationPose2D((host.Pose.Center + target.Center) * Fixed64.Half, target.RotationRadians);
            host.Result = Sample(target, onFloor ? NavigationWaterContact2D.Dry : contact, onFloor);
            host.CommitFrameMotion();
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void GuidedVolume_RenewedFlightReapproachesAnUnstartedActionAfterGravity(PathAlgorithm algorithm)
    {
        using var context = GuidedScene(MediaMap(NavigationMode2D.SideView, TraversalMedium.Gas));
        using var host = MediaHost(context, NavigationMode2D.SideView, TraversalMedium.Gas, Vector2d.Right);
        RequestMediaRoute(host, GuidedAddress(1), GuidedAddress(0), TraversalMedium.Solid, algorithm)
            .Should().Be(NavigationGuideStatus.Success);
        var grant = default(TrekRequest2D).WithFlightPermission(true);
        Step(context, host, grant);
        var landing = host.PendingTransition!.Value;

        Step(context, host, default);
        host.Pose.Center.Y.Should().BeLessThan(landing.SourcePosition.Y);
        host.PendingTransition!.Value.Matches(landing).Should().BeTrue();
        host.CurrentMedium.Should().Be(TraversalMedium.Gas);
        var target = new NavigationPose2D(landing.DestinationPosition, default);
        host.PrepareActionFrameMotion(landing, target, canFly: true).Should().Be(NavigationGuideStatus.InvalidStart);

        Step(context, host, grant);
        host.Pose.Center.Should().Be(landing.SourcePosition);
        host.PendingTransition!.Value.Matches(landing).Should().BeTrue();
        host.HasArrived.Should().BeFalse();

        context.Simulate();
        host.PrepareActionFrameMotion(landing, target, canFly: true).Should().Be(NavigationGuideStatus.Success);
        host.Accept(target.Center, Ground);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.CompletePendingTransition(landing).Should().Be(NavigationGuideStatus.Success);
        host.CurrentMedium.Should().Be(TraversalMedium.Solid);
        host.HasArrived.Should().BeTrue();
    }

    [Theory]
    [InlineData(NavigationMode2D.SideView, TraversalMedium.Gas)]
    [InlineData(NavigationMode2D.SideView, TraversalMedium.Liquid)]
    [InlineData(NavigationMode2D.TopDown, TraversalMedium.Gas)]
    [InlineData(NavigationMode2D.TopDown, TraversalMedium.Liquid)]
    public void ManualVolumeCrossings_RecycleEmptyBucketsWithoutAllocating(NavigationMode2D mode, TraversalMedium medium)
    {
        bool flying = medium == TraversalMedium.Gas;
        bool side = mode == NavigationMode2D.SideView;
        var volume = new NavigationCell(flying ? TraversalMedia.Gas : TraversalMedia.Liquid,
            flying ? TraversalCapability.Fly : TraversalCapability.Swim, default, default, Fixed64.One, Fixed64.Two);
        var home = GuidedAddress(0);
        var away = GuidedAddress(1);
        using var context = GuidedScene(new NavigationMapBuilder("side", GuidedGrid)
            .SetPlanarLayer(mode, 1, Fixed64.One).AddCell(home.Index, volume).AddCell(away.Index, volume).Build());
        using var host = MediaHost(context, mode, medium);
        var support = side ? NavigationSupportStatus.NoSupport : NavigationSupportStatus.NotApplicable;
        var water = flying ? NavigationWaterContact2D.Dry
            : side ? NavigationWaterContact2D.SideView(Fixed64.Two) : NavigationWaterContact2D.TopDown(true);
        host.Result = new NavigationMotionResult2D(host.Pose, support, water: water);
        host.RefreshSupport();
        var right = Input(Vector2d.Right);
        var left = Input(-Vector2d.Right);

        // One rider empties the departing bucket on every crossing.
        const int trips = 32;
        RoundTrips();
        var index = GridOccupantManager.GetOccupiedIndices(context.World, host).Single();
        Assert.True(GridOccupantManager.TryGetOccupancyTicket(context.World, host, index, out var before));
        var entries = new NavigationCellAddress?[2 * trips];
        int count = 0;
        host.CommittedCellChanged += cell => entries[count++] = cell?.Address;
        long bytes = AllocationTestUtility.MeasureAllocatedBytes(RoundTrips);

        Assert.Equal(entries.Length, count);
        for (int i = 0; i < count; i++)
            Assert.Equal(i % 2 == 0 ? away : home, entries[i]);
        Assert.Equal(Vector2d.Zero, host.Pose.Center);
        Assert.Equal(index, GridOccupantManager.GetOccupiedIndices(context.World, host).Single());
        Assert.True(GridOccupantManager.TryGetOccupancyTicket(context.World, host, index, out var after));
        Assert.NotEqual(before.Generation, after.Generation);
        Assert.Equal(0, bytes);

        TrekRequest2D Input(Vector2d direction) => flying
            ? default(TrekRequest2D).WithFlight(direction, true)
            : default(TrekRequest2D).WithSwim(direction);

        void RoundTrips()
        {
            for (int frame = 0; frame < trips * 8; frame++)
            {
                context.Simulate();
                host.PrepareFrameMotion(frame % 8 < 4 ? right : left);
                host.Result = new NavigationMotionResult2D(host.Request.Target, support, water: water);
                host.CommitFrameMotion();
                context.LateSimulate();
            }
        }
    }

    [Fact]
    public void StaleTakeoff_CannotSwitchMediumAfterTheAcceptedAction()
    {
        using var context = GuidedScene(MediaMap(NavigationMode2D.SideView, TraversalMedium.Gas));
        using var host = MediaHost(context, NavigationMode2D.SideView);
        host.Sample(Ground);
        host.RefreshSupport();
        host.ApplySideViewGuidedTrekRequest(GuidedAddress(0), GuidedAddress(1), SideViewPolicy, PathAlgorithm.AStar,
            MediaBudget, allowTransitions: true, destinationMedium: TraversalMedium.Gas).Should().Be(NavigationGuideStatus.Success);
        Step(context, host, default);
        var action = host.PendingTransition!.Value;
        context.Simulate();
        host.PrepareActionFrameMotion(action, new NavigationPose2D(action.DestinationPosition, Fixed64.Zero))
            .Should().Be(NavigationGuideStatus.Success);
        host.Accept(action.DestinationPosition, null);
        host.CommitFrameMotion();
        context.LateSimulate();
        context.World.TryAddGrid(new GridConfiguration(new Vector3d(20, 0, 20), new Vector3d(21, 1, 21)), out _)
            .Should().BeTrue();
        host.CompletePendingTransition(action, canFly: true).Should().Be(NavigationGuideStatus.Stale);
        host.CurrentMedium.Should().Be(TraversalMedium.Solid);
        host.HasArrived.Should().BeFalse();
        host.PendingTransition.Should().BeNull();
    }

    private static NavigationGuideStatus RequestMediaRoute(Host host, NavigationCellAddress from,
        NavigationCellAddress to, TraversalMedium destination, PathAlgorithm algorithm) =>
        host.NavigationProfile.Mode == NavigationMode2D.SideView
            ? host.ApplySideViewGuidedTrekRequest(from, to, SideViewPolicy, algorithm, MediaBudget,
                allowTransitions: true, destinationMedium: destination)
            : host.ApplyGuidedTrekRequest(to, SideViewPolicy, algorithm, MediaBudget,
                allowTransitions: true, destinationMedium: destination);

    private static Host MediaHost(TrailblazerWorldContext context, NavigationMode2D mode,
        TraversalMedium medium = TraversalMedium.Solid, Vector2d center = default,
        TraversalCapability capabilities = TraversalCapability.Fly | TraversalCapability.Swim)
    {
        var speed = (Fixed64)4;
        var settings = mode == NavigationMode2D.SideView ? Settings : NavigationMotorSettings2D.TopDown(speed);
        var body = new NavigationAgentProfile2D(mode, Fixed64.Quarter, default, default, default,
            mode == NavigationMode2D.SideView ? Fixed64.Half : default, TraversalMedia.Solid | TraversalMedia.AnyVolume,
            capabilities);
        var profile = new LocomotionProfile2D(settings)
            .WithFly(new FlyLocomotion2D(speed, (Fixed64)256, speed, speed))
            .WithWater(new WaterLocomotion2D(speed, (Fixed64)256, Fixed64.Zero, Fixed64.One));
        return new Host(profile, context, body, pose: new NavigationPose2D(center, default), medium: medium);
    }

    private static NavigationMap MediaMap(NavigationMode2D mode, TraversalMedium medium)
    {
        bool flying = medium == TraversalMedium.Gas;
        var capability = flying ? TraversalCapability.Fly : TraversalCapability.Swim;
        var floor = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None, default, default, Fixed64.One, Fixed64.Two);
        var volume = new NavigationCell(flying ? TraversalMedia.Gas : TraversalMedia.Liquid,
            capability, default, default, Fixed64.One, Fixed64.Two);
        var home = GuidedAddress(0);
        var entry = GuidedAddress(1);
        var builder = new NavigationMapBuilder("side", GuidedGrid).SetPlanarLayer(mode, 1, Fixed64.One)
            .AddCell(home.Index, floor).AddCell(entry.Index, volume).AddCell(UpperVolume.Index, volume);
        if (mode == NavigationMode2D.SideView)
            builder.AddPlanarSupport(home.Index, new(-Fixed64.Half, -Fixed64.Quarter), new(Fixed64.Half, -Fixed64.Quarter));
        return builder.AddTransition(new TraversalTransitionDefinition("enter",
                flying ? TraversalTransitionType.Takeoff : TraversalTransitionType.SwimEntry,
                home.Index, TraversalMedium.Solid, entry, medium, capability, Fixed64.One))
            .AddTransition(new TraversalTransitionDefinition("leave",
                flying ? TraversalTransitionType.Landing : TraversalTransitionType.SwimExit,
                entry.Index, medium, home, TraversalMedium.Solid, capability, Fixed64.One)).Build();
    }
}
