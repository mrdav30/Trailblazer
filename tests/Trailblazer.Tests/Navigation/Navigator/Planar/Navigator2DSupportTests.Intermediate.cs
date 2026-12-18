using FixedMathSharp;
using FluentAssertions;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Navigator capability and module checks for a volume between two Solid endpoints.</content>
public sealed partial class Navigator2DSupportTests
{
    [Theory]
    [InlineData(NavigationMode2D.SideView, TraversalMedium.Gas, PathAlgorithm.AStar)]
    [InlineData(NavigationMode2D.SideView, TraversalMedium.Liquid, PathAlgorithm.FlowField)]
    [InlineData(NavigationMode2D.TopDown, TraversalMedium.Gas, PathAlgorithm.FlowField)]
    [InlineData(NavigationMode2D.TopDown, TraversalMedium.Liquid, PathAlgorithm.AStar)]
    public void IntermediateVolumeRequiresBodyCapabilityEvenWhenTheMapOmitsIt(
        NavigationMode2D mode, TraversalMedium medium, PathAlgorithm algorithm)
    {
        bool side = mode == NavigationMode2D.SideView;
        bool flying = medium == TraversalMedium.Gas;
        var start = new NavigationCellAddress("side", new VoxelIndex(0, 1, 0));
        var end = new NavigationCellAddress("side", new VoxelIndex(0, 1, 2));
        using var context = GuidedScene(IntermediateMap(mode, medium, start, end));
        var initial = new Vector2d(0, -1);
        using (var denied = MediaHost(context, mode, center: initial,
            capabilities: flying ? TraversalCapability.Swim : TraversalCapability.Fly))
        {
            denied.Result = Sample(denied.Pose, supported: true);
            denied.RefreshSupport();
            Request(denied).Should().Be(NavigationGuideStatus.NoPath);
            denied.PendingTransition.Should().BeNull();
            denied.CurrentMedium.Should().Be(TraversalMedium.Solid);
        }

        using var host = MediaHost(context, mode, center: initial);
        host.Result = Sample(host.Pose, supported: true);
        host.RefreshSupport();
        host.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        Request(host).Should().Be(NavigationGuideStatus.Pending);
        AwaitAction(supported: true);
        var enter = host.PendingTransition!.Value;
        enter.DestinationMedium.Should().Be(medium);
        Accept(enter, supported: false);

        // The acquired route remains valid. The missing locomotion blocks the physical handoff.
        var profile = host.Motor.Handler.Profile;
        host.SetLocomotionProfile(flying ? profile.WithoutFly() : profile.WithoutWater());
        host.CompletePendingTransition(enter, canFly: flying).Should().Be(NavigationGuideStatus.InvalidEnd);
        host.CurrentMedium.Should().Be(TraversalMedium.Solid);
        host.SetLocomotionProfile(profile);
        host.RefreshSupport();
        host.CompletePendingTransition(enter, canFly: flying).Should().Be(NavigationGuideStatus.Success);
        host.CurrentMedium.Should().Be(medium);
        host.HasArrived.Should().BeFalse();

        AwaitAction(supported: false);
        var exit = host.PendingTransition!.Value;
        exit.SourceMedium.Should().Be(medium);
        exit.DestinationAddress.Should().Be(end);
        Accept(exit, supported: true);
        host.CompletePendingTransition(exit).Should().Be(NavigationGuideStatus.Success);
        host.HasArrived.Should().BeTrue();
        host.CurrentMedium.Should().Be(TraversalMedium.Solid);
        host.LastCommittedCell!.Value.Address.Should().Be(end);

        NavigationGuideStatus Request(Host actor) => side
            ? actor.ApplySideViewGuidedTrekRequest(start, end, SideViewPolicy, algorithm, MediaBudget, allowTransitions: true)
            : actor.ApplyGuidedTrekRequest(end, SideViewPolicy, algorithm, MediaBudget, allowTransitions: true);

        NavigationMotionResult2D Sample(NavigationPose2D pose, bool supported)
        {
            var water = supported || flying ? NavigationWaterContact2D.Dry
                : side ? NavigationWaterContact2D.SideView(Fixed64.Two) : NavigationWaterContact2D.TopDown(true);
            if (!side)
                return new(pose, NavigationSupportStatus.NotApplicable, water: water);
            return supported ? new(pose, NavigationSupportStatus.Found, Ground, water)
                : new(pose, NavigationSupportStatus.NoSupport, water: water);
        }

        void AwaitAction(bool supported)
        {
            var input = default(TrekRequest2D).WithFlightPermission(!supported && flying);
            for (int frame = 0; frame < 128 && !host.PendingTransition.HasValue; frame++)
            {
                context.Simulate();
                host.PrepareFrameMotion(input);
                host.Result = Sample(host.Request.Target, supported);
                host.CommitFrameMotion();
                context.LateSimulate();
            }
            host.PendingTransition.Should().NotBeNull(
                "the actor reached the action anchor (position {0}, velocity {1}, medium {2}, guidance {3})",
                host.Pose.Center, host.Velocity, host.CurrentMedium, host.GuidanceStatus);
        }

        void Accept(NavigationTransitionInstruction2D action, bool supported)
        {
            context.Simulate();
            var pose = new NavigationPose2D(action.DestinationPosition, default);
            if (action.SourceMedium == TraversalMedium.Gas)
                host.PrepareActionFrameMotion(action, pose).Should().Be(NavigationGuideStatus.InvalidStart);
            host.PrepareActionFrameMotion(action, pose, canFly: flying).Should().Be(NavigationGuideStatus.Success);
            host.Result = Sample(pose, supported);
            host.CommitFrameMotion();
            context.LateSimulate();
        }
    }

    private static NavigationMap IntermediateMap(NavigationMode2D mode, TraversalMedium medium,
        NavigationCellAddress start, NavigationCellAddress end)
    {
        bool flying = medium == TraversalMedium.Gas;
        var middle = GuidedAddress(1);
        var floor = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None,
            default, default, Fixed64.One, Fixed64.Two);
        var volume = new NavigationCell(flying ? TraversalMedia.Gas : TraversalMedia.Liquid,
            TraversalCapability.None, default, default, Fixed64.One, Fixed64.Two);
        var builder = new NavigationMapBuilder("side", GuidedGrid).SetPlanarLayer(mode, 1, Fixed64.One)
            .AddCell(start.Index, floor).AddCell(middle.Index, volume).AddCell(end.Index, floor);
        if (mode == NavigationMode2D.SideView)
        {
            var low = -Fixed64.One - Fixed64.Quarter;
            var high = Fixed64.One - Fixed64.Quarter;
            builder.AddPlanarSupport(start.Index, new(-Fixed64.Half, low), new(Fixed64.Half, low))
                .AddPlanarSupport(end.Index, new(-Fixed64.Half, high), new(Fixed64.Half, high));
        }
        return builder.AddTransition(new TraversalTransitionDefinition("enter",
                flying ? TraversalTransitionType.Takeoff : TraversalTransitionType.SwimEntry,
                start.Index, TraversalMedium.Solid, middle, medium, actionCost: Fixed64.One))
            .AddTransition(new TraversalTransitionDefinition("leave",
                flying ? TraversalTransitionType.Landing : TraversalTransitionType.SwimExit,
                middle.Index, medium, end, TraversalMedium.Solid, actionCost: Fixed64.One)).Build();
    }
}
