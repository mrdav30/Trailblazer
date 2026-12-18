using System;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Checks recovery from unavailable proofs and accepted motion away from the original flight anchor.</content>
public sealed partial class Navigator2DSupportTests
{
    [Fact]
    public void VolumeLandingWithoutACellCannotRepublishThePreviousCellInTheNewMedium()
    {
        using var context = GuidedScene(MediaMap(NavigationMode2D.SideView, TraversalMedium.Gas));
        using var host = MediaHost(context, NavigationMode2D.SideView);
        host.Sample(Ground);
        host.RefreshSupport();
        host.ApplySideViewGuidedTrekRequest(GuidedAddress(0), UpperVolume, SideViewPolicy, PathAlgorithm.AStar,
            MediaBudget, allowTransitions: true, destinationMedium: TraversalMedium.Gas).Should().Be(NavigationGuideStatus.Success);
        host.TryReplaceNavigationProfile(Profile).Should().Be(NavigationProfileReplacementStatus.GuidanceIncompatible);
        Step(context, host, default);
        var action = host.PendingTransition!.Value;
        var target = new NavigationPose2D(action.DestinationPosition, default);
        context.Simulate();
        host.PrepareActionFrameMotion(action, target).Should().Be(NavigationGuideStatus.Success);
        host.Accept(target.Center, null);
        WithNoSnapshots(context, host.CommitFrameMotion);
        context.LateSimulate();
        host.CompletePendingTransition(action, true).Should().Be(NavigationGuideStatus.InvalidEnd);
        host.CurrentMedium.Should().Be(TraversalMedium.Solid);

        context.Simulate();
        host.PrepareActionFrameMotion(action, target).Should().Be(NavigationGuideStatus.Success);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.CommittedCellChanged += changed =>
        {
            changed!.Value.Address.Should().Be(GuidedAddress(1));
            changed.Value.Medium.Should().Be(TraversalMedium.Gas);
            Action cancel = host.CancelGuidance;
            cancel.Should().Throw<InvalidOperationException>();
        };
        host.CompletePendingTransition(action, true).Should().Be(NavigationGuideStatus.Success);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void ScheduledVolumeConnectorReprovesTheCapsuleAndReacquiresFromTheAcceptedCell(PathAlgorithm algorithm)
    {
        using var context = GuidedScene(MediaMap(NavigationMode2D.SideView, TraversalMedium.Gas));
        using var host = MediaHost(context, NavigationMode2D.SideView, TraversalMedium.Gas, Vector2d.Right);
        var input = default(TrekRequest2D).WithFlightPermission(true);
        host.ApplySideViewGuidedTrekRequest(UpperVolume, UpperVolume, SideViewPolicy, algorithm, MediaBudget)
            .Should().Be(NavigationGuideStatus.InvalidStart);
        WithNoSnapshots(context, () => host.ApplySideViewGuidedTrekRequest(GuidedAddress(1), UpperVolume,
            SideViewPolicy, algorithm, MediaBudget).Should().Be(NavigationGuideStatus.CapacityExceeded));
        host.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        host.ApplySideViewGuidedTrekRequest(GuidedAddress(1), UpperVolume, SideViewPolicy, algorithm, MediaBudget)
            .Should().Be(NavigationGuideStatus.Pending);
        context.Simulate();
        host.PrepareFrameMotion();
        host.Accept(Vector2d.Right + Vector2d.Forward * Fixed64.Half, null);
        host.CommitFrameMotion();
        context.LateSimulate();
        var scheduler = context.Guides.Scheduler;
        for (int i = 0; i < 128 && scheduler.RetainedValidationInterestCount == 0; i++)
            Step(context, host, input);
        scheduler.RetainedValidationInterestCount.Should().Be(1);
        for (int i = 0; i < 32 && scheduler.RetainedValidationInterestCount != 0; i++)
            Step(context, host, input);
        host.Pose.Center.Should().Be(Vector2d.Right);
        scheduler.RetainedValidationInterestCount.Should().Be(0);

        context.Simulate();
        WithNoSnapshots(context, () => host.PrepareFrameMotion(input));
        host.Request.Target.Center.Should().Be(Vector2d.Right);
        host.Accept(host.Request.Target.Center, null);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.CapacityExceeded);
        for (int i = 0; i < 3; i++)
            Step(context, host, input);
        host.LastCommittedCell!.Value.Address.Should().Be(UpperVolume);
        host.HasArrived.Should().BeFalse();
        host.ConfigureAcquisitionMode(NavigationAcquisitionMode.Immediate);
        context.World.TryAddGrid(new GridConfiguration(new Vector3d(20, 0, 20), new Vector3d(21, 1, 21)), out _)
            .Should().BeTrue();
        Step(context, host, input);
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Stale);
        for (int i = 0; i < 8 && !host.HasArrived; i++)
            Step(context, host, input);
        host.HasArrived.Should().BeTrue();
        host.Pose.Center.Should().Be(Vector2d.Right + Vector2d.Forward);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GuidedVolumeRevalidatesTheActualSweepAndRejectsStaleCommit(bool displaced)
    {
        using var context = GuidedScene(MediaMap(NavigationMode2D.SideView, TraversalMedium.Gas));
        using var host = MediaHost(context, NavigationMode2D.SideView, TraversalMedium.Gas, Vector2d.Right);
        host.ApplySideViewGuidedTrekRequest(GuidedAddress(1), UpperVolume, SideViewPolicy, PathAlgorithm.AStar,
            MediaBudget).Should().Be(NavigationGuideStatus.Success);
        var grant = new TrekRequest2D(null, true, blockJump: true).WithFlightPermission(true);
        Step(context, host, grant);
        if (displaced)
        {
            // The host moved into a Solid-only cell while permission was absent.
            context.Simulate();
            host.PrepareFrameMotion();
            host.Accept(Vector2d.Zero, null);
            host.CommitFrameMotion();
            context.LateSimulate();
            Step(context, host, grant);
            host.GuidanceStatus.Should().Be(NavigationGuideStatus.NoPath);
            host.Pose.Center.Should().Be(Vector2d.Zero);
        }
        else
        {
            context.Simulate();
            host.PrepareFrameMotion(grant);
            host.Request.Target.Center.Should().Be(Vector2d.Right + Vector2d.Forward * Fixed64.Quarter);
            context.World.TryAddGrid(new GridConfiguration(new Vector3d(20, 0, 20), new Vector3d(21, 1, 21)), out _)
                .Should().BeTrue();
            host.Accept(host.Request.Target.Center, null);
            host.CommitFrameMotion();
            context.LateSimulate();
            host.GuidanceStatus.Should().Be(NavigationGuideStatus.Stale);
        }
        host.HasArrived.Should().BeFalse();
        host.CurrentMedium.Should().Be(TraversalMedium.Gas);
    }

    [Fact]
    public void GuidedVolumeManualMoveRetiresTheRouteButCannotWalkThroughWater()
    {
        using var context = GuidedScene(MediaMap(NavigationMode2D.SideView, TraversalMedium.Liquid));
        using var host = MediaHost(context, NavigationMode2D.SideView, TraversalMedium.Liquid, Vector2d.Right);
        var wet = NavigationWaterContact2D.SideView(Fixed64.Two);
        host.Result = new NavigationMotionResult2D(host.Pose, NavigationSupportStatus.NoSupport, water: wet);
        host.RefreshSupport();
        host.ApplySideViewGuidedTrekRequest(GuidedAddress(1), UpperVolume, SideViewPolicy, PathAlgorithm.AStar,
            MediaBudget).Should().Be(NavigationGuideStatus.Success);
        context.Simulate();
        host.PrepareFrameMotion(Vector2d.Right);
        host.Request.Target.Center.Should().Be(Vector2d.Right);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.GuidanceStatus.Should().BeNull();
        host.Motor.Handler.Water!.IsInLiquid.Should().BeTrue();
        host.Motor.Handler.Water.IsSwimming.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GuidedVolumeFlightYieldsToFreshContactOnlyWithAnEnabledWaterModule(bool waterEnabled)
    {
        using var context = GuidedScene(MediaMap(NavigationMode2D.SideView, TraversalMedium.Gas));
        using var host = MediaHost(context, NavigationMode2D.SideView, TraversalMedium.Gas, Vector2d.Right);
        if (!waterEnabled)
            host.SetLocomotionProfile(host.Motor.Handler.Profile.WithoutWater());
        var wet = NavigationWaterContact2D.SideView(Fixed64.Two);
        host.Result = new NavigationMotionResult2D(host.Pose, NavigationSupportStatus.NoSupport, water: wet);
        host.RefreshSupport();
        host.ApplySideViewGuidedTrekRequest(GuidedAddress(1), UpperVolume, SideViewPolicy, PathAlgorithm.AStar,
            MediaBudget).Should().Be(NavigationGuideStatus.Success);
        for (int frame = 0; frame < 2; frame++)
        {
            context.Simulate();
            host.PrepareFrameMotion(default(TrekRequest2D).WithFlightPermission(true));
            host.Result = new NavigationMotionResult2D(host.Request.Target, NavigationSupportStatus.NoSupport, water: wet);
            host.CommitFrameMotion();
            context.LateSimulate();
        }
        host.GuidanceStatus.Should().Be(waterEnabled ? NavigationGuideStatus.Pending : NavigationGuideStatus.Success);
        host.Pose.Center.Y.Should().Be(waterEnabled ? Fixed64.Zero : Fixed64.Quarter);
        host.Motor.Handler.Fly!.IsFlying.Should().Be(!waterEnabled);
    }

    private static void WithNoSnapshots(TrailblazerWorldContext context, Action action)
    {
        var leases = new NavigationWorldGraphLease?[context.Settings.MaxConcurrentSnapshotLeases];
        try
        {
            for (int i = 0; i < leases.Length; i++)
                leases[i] = TestRequire.NotNull(context.Pathing.TryAcquireNavigationGraph());
            action();
        }
        finally
        {
            foreach (var lease in leases)
                lease?.Dispose();
        }
    }
}
