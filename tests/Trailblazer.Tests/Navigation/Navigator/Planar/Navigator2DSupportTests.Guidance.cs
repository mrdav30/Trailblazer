using System;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DSupportTests
{
    private static readonly NavigationAreaPolicyKey SideViewPolicy = new("route", 1);
    private static readonly NavigationWorkBudget SideViewBudget = new(4096, 2, 64, 128, 0, 0, 0, 0, 0, 4096, 0);
    private static readonly Vector2d HighAnchor = new(Fixed64.One, Fixed64.Quarter);
    private static readonly Vector2d Bend = new(Fixed64.Zero, Fixed64.Quarter);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void PassiveWater_RetainsSolidRouteUntilDry(bool deniedFlight, bool scheduled)
    {
        using var context = GuidedStepScene(flat: true);
        var profile = new LocomotionProfile2D(Settings).WithWater(new WaterLocomotion2D(
            (Fixed64)4, (Fixed64)256, Fixed64.Zero, Fixed64.One));
        using var host = new Host(profile, context);
        host.Sample(Ground);
        host.RefreshSupport();
        if (scheduled)
            host.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        var status = scheduled ? NavigationGuideStatus.Pending : NavigationGuideStatus.Success;
        ApplySideView(host).Should().Be(status);
        var pool = NavigationWaterContact2D.SideView(Fixed64.Two);
        host.Result = new NavigationMotionResult2D(host.Pose, NavigationSupportStatus.NoSupport, water: pool);
        host.RefreshSupport();

        for (int frame = 0; frame < 16; frame++)
        {
            context.Simulate();
            host.PrepareFrameMotion(deniedFlight ? default(TrekRequest2D).WithFlight(Vector2d.Right, false) : default);
            host.Request.Target.Center.Should().Be(host.Pose.Center);
            host.CommitFrameMotion();
            context.LateSimulate();
            host.GuidanceStatus.Should().Be(status);
        }
        host.Motor.Handler.Water!.UnderwaterTimer.Should().Be(Fixed64.One);
        if (scheduled)
            context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);

        host.Sample(Ground);
        host.RefreshSupport();
        for (int frame = 0; frame < 64 && host.Pose.Center == Vector2d.Zero; frame++)
            Step(context, host, default);
        host.Pose.Center.Should().Be(Vector2d.Right * Fixed64.Quarter);
    }

    [Theory]
    [InlineData(TraversalMedium.Gas, TrekRate.Fast)]
    [InlineData(TraversalMedium.Liquid, TrekRate.Fast)]
    [InlineData(TraversalMedium.Gas, TrekRate.Moderate)]
    [InlineData(TraversalMedium.Liquid, TrekRate.Moderate)]
    public void HorizontalVolumeLeg_PreservesMotorGravityAndBuoyancy(TraversalMedium medium, TrekRate rate)
    {
        bool flying = medium == TraversalMedium.Gas;
        var cell = new NavigationCell(TraversalMedia.AnyVolume, TraversalCapability.None,
            default, default, Fixed64.One, Fixed64.Two);
        using var context = GuidedScene(new NavigationMapBuilder("side", GuidedGrid)
            .SetPlanarLayer(NavigationMode2D.SideView, 1, Fixed64.One)
            .AddCell(GuidedAddress(0).Index, cell).AddCell(GuidedAddress(1).Index, cell).Build());
        using var host = MediaHost(context, NavigationMode2D.SideView, medium);
        var profile = new LocomotionProfile2D(Settings)
            .WithFly(new FlyLocomotion2D((Fixed64)4, (Fixed64)256, gravityCompensation: Fixed64.Zero))
            .WithWater(new WaterLocomotion2D((Fixed64)4, (Fixed64)256, Fixed64.Zero, Fixed64.Two));
        host.SetLocomotionProfile(profile);
        NavigationMotionResult2D Sample(NavigationPose2D pose) => new(pose, NavigationSupportStatus.NoSupport,
            water: flying ? NavigationWaterContact2D.Dry : NavigationWaterContact2D.SideView(Fixed64.Two));
        host.Result = Sample(host.Pose);
        host.RefreshSupport();
        host.ApplySideViewGuidedTrekRequest(GuidedAddress(0), GuidedAddress(1), SideViewPolicy,
            PathAlgorithm.AStar, MediaBudget).Should().Be(NavigationGuideStatus.Success);
        var grant = default(TrekRequest2D).WithRate(rate).WithFlightPermission(flying);
        context.Simulate();
        host.PrepareFrameMotion(grant);
        host.Request.Target.Center.Should().Be(Vector2d.Zero);
        host.CommitFrameMotion();
        context.LateSimulate();

        var direct = new NavMotor2D(context, NavigationMode2D.SideView, Sample(host.Pose),
            profile.CreateForActor(), host.NavigationProfile.Capabilities);
        context.Simulate();
        var expected = direct.PrepareFrameMotion(flying
            ? default(TrekRequest2D).WithFlight(Vector2d.Right, true).WithRate(rate)
            : default(TrekRequest2D).WithSwim(Vector2d.Right).WithRate(rate));
        host.PrepareFrameMotion(grant);
        host.Result = Sample(host.Request.Target);
        direct.CommitFrameMotion(Sample(expected.Target));
        host.CommitFrameMotion();
        context.LateSimulate();
        var travel = rate == TrekRate.Fast ? Fixed64.Quarter : Fixed64.FromFraction(1, 8);
        expected.Target.Center.Should().Be(new Vector2d(travel, flying ? -context.DeltaTime : context.DeltaTime));
        host.Pose.Center.Should().Be(expected.Target.Center);
        host.Velocity.Should().Be(direct.Velocity);

        // The default ascent limit at half speed cannot overcome uncompensated gravity here.
        // Restore full steering on the same guide for the correction back to the anchor.
        grant = grant.WithRate(TrekRate.Fast);
        for (int frame = 0; frame < 16 && !host.HasArrived; frame++)
        {
            context.Simulate();
            host.PrepareFrameMotion(grant);
            host.Result = Sample(host.Request.Target);
            host.CommitFrameMotion();
            context.LateSimulate();
        }
        host.HasArrived.Should().BeTrue();
        host.Pose.Center.Should().Be(Vector2d.Right);
    }

    [Fact]
    public void SideViewSwim_DryGuidanceEntersWaterAndFreshContactTakesPriorityOverFlight()
    {
        using var context = GuidedStepScene(flat: true);
        var body = new NavigationAgentProfile2D(Profile.Mode, Profile.Radius, Profile.AxisLength, Profile.MaxStepUp,
            Profile.MaxDropDown, Profile.MinimumSupportNormalDot, Profile.AllowedMedia,
            TraversalCapability.Jump | TraversalCapability.Fly | TraversalCapability.Swim);
        var profile = new LocomotionProfile2D(Settings).WithFly()
            .WithWater(new WaterLocomotion2D((Fixed64)4, (Fixed64)256, Fixed64.Zero));
        using var host = new Host(profile, context, body);
        var water = host.Motor.Handler.Water!;
        host.Result = new NavigationMotionResult2D(host.Pose, NavigationSupportStatus.Found, Ground, NavigationWaterContact2D.Dry);
        host.RefreshSupport();
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        var swim = default(TrekRequest2D).WithSwim(Vector2d.Forward);
        Step(context, host, swim);
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Success);
        water.IsInLiquid.Should().BeFalse();

        context.Simulate();
        host.PrepareFrameMotion(swim);
        host.Request.Target.Center.Should().Be(Vector2d.Right * Fixed64.Quarter);
        var pool = NavigationWaterContact2D.SideView(Fixed64.One);
        host.Result = new NavigationMotionResult2D(host.Request.Target, NavigationSupportStatus.Found, Ground, pool);
        host.CommitFrameMotion();
        context.LateSimulate();
        water.IsSwimming.Should().BeTrue();
        host.IsGrounded.Should().BeFalse();
        water.UnderwaterTimer.Should().Be(context.DeltaTime);

        context.Simulate();
        host.PrepareFrameMotion(swim.WithJumpHeld().WithControlledDescent().WithFlight(Vector2d.Right, true));
        host.Request.Target.Center.Should().Be(host.Pose.Center + Vector2d.Forward * Fixed64.Quarter);
        host.Result = new NavigationMotionResult2D(host.Request.Target, NavigationSupportStatus.NoSupport, water: pool);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.GuidanceStatus.Should().BeNull();
        host.Motor.Handler.Fly!.IsFlying.Should().BeFalse();
        host.Velocity.Should().Be(Vector2d.Forward * (Fixed64)4);
        water.UnderwaterTimer.Should().Be(context.DeltaTime * Fixed64.Two);

        // One skipped frame invalidates contact. Only a fresh grant admits flight.
        context.Simulate();
        context.LateSimulate();
        Step(context, host, default(TrekRequest2D).WithFlight(Vector2d.Right, true).WithSwim(Vector2d.Forward));
        host.Motor.Handler.Fly.IsFlying.Should().BeTrue();
        water.IsInLiquid.Should().BeFalse();
        water.UnderwaterTimer.Should().Be(context.DeltaTime * Fixed64.Two);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public void SideViewFlight_OnlyAnAdmittedTakeoffReplacesGuidanceAndBypassesCarry(bool? grant)
    {
        using var context = GuidedStepScene(flat: true);
        var body = new NavigationAgentProfile2D(Profile.Mode, Profile.Radius, Profile.AxisLength, Profile.MaxStepUp,
            Profile.MaxDropDown, Profile.MinimumSupportNormalDot, Profile.AllowedMedia,
            TraversalCapability.Jump | TraversalCapability.Fly);
        var profile = new LocomotionProfile2D(Settings)
            .WithFly(new FlyLocomotion2D((Fixed64)4, (Fixed64)256, (Fixed64)8));
        using var host = new Host(profile, context, body);
        host.Sample(Ground);
        host.RefreshSupport();
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        Step(context, host, default);
        Step(context, host, default(TrekRequest2D).WithFlight(Vector2d.Forward, grant));
        host.Pose.Center.Should().Be(Vector2d.Right * Fixed64.Quarter);
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Success);
        host.Motor.Handler.Fly!.IsFlying.Should().BeFalse();

        host.Sample(new NavigationSupport2D(default, Vector2d.Forward, Fixed64.One,
            new NavigationCarrier2D(7, 11, default, default)));
        host.RefreshSupport();
        host.OnCarrier = () => Assert.Fail("Takeoff must not sample carrier motion.");
        host.Motor.Handler.Move.IsEnabled = false;
        context.Simulate();
        host.PrepareFrameMotion(new TrekRequest2D(null, true).WithFlight(Vector2d.Forward, true));
        host.Request.Target.Center.Should().Be(host.Pose.Center + Vector2d.Forward * Fixed64.Half);
        host.Motor.Handler.Fly.IsFlying.Should().BeFalse();
        host.Accept(host.Pose.Center + Vector2d.Forward * Fixed64.Quarter, null);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.GuidanceStatus.Should().BeNull();
        host.Motor.Handler.Fly.IsFlying.Should().BeTrue();
        host.Velocity.Should().Be(Vector2d.Forward * (Fixed64)4);
        host.IsGrounded.Should().BeFalse();
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void SideViewArrivalRegionFinishesTheProvedFinalLegWithFreshSupport(PathAlgorithm algorithm,
        bool invalidateAtCommit)
    {
        var grid = new GridConfiguration(GuidedGrid.BoundsMin, new Vector3d(2, 1, 1));
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        context.Forces.GravityForce = (Fixed64)16;
        context.World.TryAddGrid(grid, out _).Should().BeTrue();
        var policy = new NavigationAreaPolicy(SideViewPolicy, new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        context.Pathing.Admit(new NavigationAreaPolicyCommitOperation(policy, 1, 1)).Should().BeTrue();
        PublishGuidedMap(context, GuidedMap(grid, 1, Fixed64.One, flat: true), 2);
        using var host = new Host(context);
        host.Sample(SupportAt(Vector2d.Zero));
        host.RefreshSupport();
        var blocked = GuidedAddress(2);
        var budget = new NavigationWorkBudget(4096, 32, 64, 128, 0, 0, 0, 0, 0, 4096, 0);
        host.ApplySideViewGuidedTrekRequest(GuidedAddress(0), blocked, SideViewPolicy, algorithm, budget,
            arrivalRadius: Fixed64.One + Fixed64.Half).Should().Be(NavigationGuideStatus.Success);
        var boundary = Vector2d.Right * Fixed64.Half;
        bool clipped = false;
        for (int frame = 0; frame < 24 && !host.HasArrived; frame++)
        {
            context.Simulate();
            host.PrepareFrameMotion();
            Vector2d target = host.Request.Target.Center;
            bool justOutside = !clipped && target == boundary;
            Vector2d accepted = justOutside ? boundary - Vector2d.Right * Fixed64.MinIncrement : target;
            host.Accept(accepted, new NavigationSupport2D(new Vector2d(accepted.X, -Fixed64.Half),
                Vector2d.Forward, Fixed64.One));
            bool invalidated = invalidateAtCommit && accepted.X >= boundary.X;
            if (invalidated)
                host.OnRead = () => context.World.TryAddGrid(
                    new GridConfiguration(new Vector3d(10, 0, 10), new Vector3d(11, 1, 11)), out _).Should().BeTrue();
            host.CommitFrameMotion();
            context.LateSimulate();
            if (invalidated)
            {
                host.Pose.Center.Should().Be(accepted);
                host.HasArrived.Should().BeFalse();
                host.GuidanceStatus.Should().Be(NavigationGuideStatus.Stale);
                return;
            }
            if (justOutside)
            {
                host.HasArrived.Should().BeFalse();
                clipped = true;
            }
        }
        clipped.Should().BeTrue();
        invalidateAtCommit.Should().BeFalse();
        host.IsGrounded.Should().BeTrue();
        host.HasArrived.Should().BeTrue();
        host.Pose.Center.X.Should().BeGreaterThanOrEqualTo(boundary.X).And.BeLessThan(Fixed64.One);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate, false)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate, true)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled, true)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled, false)]
    public void GuidedStepHonorsItsStagesAndClippedAcceptedMotion(PathAlgorithm algorithm,
        NavigationAcquisitionMode mode, bool descending)
    {
        using var context = GuidedStepScene();
        var start = descending ? HighAnchor : Vector2d.Zero;
        var end = descending ? Vector2d.Zero : HighAnchor;
        var settings = NavigationMotorSettings2D.SideView(Fixed64.Two, (Fixed64)4);
        using var host = new Host(context, settings: settings, pose: new NavigationPose2D(start, Fixed64.Zero));
        host.Sample(SupportAt(start));
        host.RefreshSupport();
        host.ConfigureAcquisitionMode(mode);
        host.ConfigurePathRechecks(1, 0);
        ApplySideView(host, descending, algorithm).Should().Be(mode == NavigationAcquisitionMode.Scheduled
            ? NavigationGuideStatus.Pending : NavigationGuideStatus.Success);
        bool clipped = false;
        bool clippedArrival = false;
        bool acceptedBend = false;
        for (int frame = 0; frame < 128 && !host.HasArrived; frame++)
        {
            context.Simulate();
            Vector2d before = host.Pose.Center;
            host.PrepareFrameMotion();
            var target = host.Request.Target.Center;
            host.Pose.Center.Should().Be(before);
            if (!acceptedBend)
            {
                if (descending)
                    target.Y.Should().Be(Fixed64.Quarter);
                else
                    target.X.Should().Be(Fixed64.Zero);
            }
            else if (descending)
                target.X.Should().Be(Fixed64.Zero);
            else
                target.Y.Should().Be(Fixed64.Quarter);
            (target - before).Magnitude.Should().BeLessThanOrEqualTo(Fixed64.FromFraction(1, 8));
            if (!clipped && target != before)
            {
                target = (before + target) * Fixed64.Half;
                clipped = true;
            }
            bool oneRawShort = !clippedArrival && target == end;
            if (oneRawShort)
                target += Vector2d.Sign(before - end) * Fixed64.MinIncrement;
            var support = oneRawShort
                ? new NavigationSupport2D(new Vector2d(target.X, end.Y - Fixed64.Half), Vector2d.Forward, Fixed64.One)
                : SupportAt(target);
            host.Accept(target, support);
            host.CommitFrameMotion();
            context.LateSimulate();
            if (oneRawShort)
            {
                host.IsGrounded.Should().BeTrue();
                host.HasArrived.Should().BeFalse();
                clippedArrival = true;
            }
            acceptedBend |= target == Bend;
        }
        clipped.Should().BeTrue();
        clippedArrival.Should().BeTrue();
        acceptedBend.Should().BeTrue();
        host.Pose.Center.Should().Be(end);
        host.IsGrounded.Should().BeTrue();
        host.HasArrived.Should().BeTrue();
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Success);
        host.GuideCost.Should().Be(Fixed64.One + Fixed64.Quarter);
        context.Guides.Scheduler.RetainedRequestCount.Should().Be(0);
        context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SideViewCommitRequiresLiveLandingAndRejectsOffStageAcceptedMotion(bool deflect)
    {
        using var context = GuidedStepScene();
        using var host = new Host(context);
        host.Sample(SupportAt(Vector2d.Zero));
        host.RefreshSupport();
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        Vector2d accepted = default;
        for (int i = 0; i < 16; i++)
        {
            context.Simulate();
            host.PrepareFrameMotion();
            Vector2d target = host.Request.Target.Center;
            bool fail = deflect ? target == Bend : target == HighAnchor;
            accepted = fail && deflect ? new Vector2d(Fixed64.MinIncrement, target.Y) : target;
            host.Accept(accepted, fail ? null : SupportAt(accepted));
            host.CommitFrameMotion();
            context.LateSimulate();
            if (fail)
                break;
        }
        host.Pose.Center.Should().Be(accepted);
        host.HasArrived.Should().BeFalse();
        host.LastStepOutcome.Should().Be(deflect ? NavigationStepOutcome.Deflected : NavigationStepOutcome.Accepted);
        host.GuidanceStatus.Should().Be(deflect ? NavigationGuideStatus.InvalidStart : NavigationGuideStatus.InvalidEnd);
        context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);
        context.Simulate();
        host.PrepareFrameMotion();
        host.Request.Target.Center.Y.Should().Be(accepted.Y - Fixed64.FromFraction(1, 16));
    }

    [Fact]
    public void ImmediateSideViewGuidanceLetsCarrierMoveAndRejectsTheOldOrigin()
    {
        using var context = GuidedStepScene();
        using var host = new Host(context);
        using var steering = new NavSteering2D(context, "side", Guid.Parse("d3516476-cc76-48b2-a4fb-78abc68f063d"),
            new NavigationMotionResult2D(host.Pose, NavigationSupportStatus.Found, Ground), host.NavigationProfile);
        steering.ApplySideViewGuidedTrekRequest(GuidedAddress(0), GuidedAddress(1), SideViewPolicy,
            PathAlgorithm.AStar, SideViewBudget).Should().Be(NavigationGuideStatus.Success);
        var carrier = new NavigationCarrier2D(7, 11, new NavigationPose2D(Vector2d.Zero, Fixed64.Pi / 3),
            new Vector2d(3, 2));
        host.Sample(new NavigationSupport2D(SupportAt(Vector2d.Zero)!.Value.Point, Vector2d.Forward, Fixed64.One, carrier));
        host.RefreshSupport();
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        var moved = new Vector2d(Fixed64.FromFraction(1, 8), Fixed64.Zero);
        host.CarrierPose = new NavigationPose2D(moved, carrier.Pose.RotationRadians);
        int reads = 0;
        host.OnCarrier = () => reads++;
        context.Simulate();
        steering.PrepareStep(Fixed64.One, carried: true).Should().Be(Vector2d.Zero);
        steering.CommitStep(new NavigationMotionResult2D(new NavigationPose2D(moved, default), NavigationSupportStatus.Found, Ground));
        host.PrepareFrameMotion();
        host.Request.Target.Center.Should().Be(moved);
        host.Accept(moved, Ground);
        host.CommitFrameMotion();
        context.LateSimulate();
        reads.Should().Be(1);
        host.Pose.Center.Should().Be(moved);
        steering.Pose.Center.Should().Be(moved);
        steering.GuidanceStatus.Should().Be(host.GuidanceStatus);
        // The motor requested carry. The independent guide held position and the host added carry.
        host.LastStepOutcome.Should().Be(NavigationStepOutcome.Accepted);
        steering.LastStepOutcome.Should().Be(NavigationStepOutcome.Deflected);
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.InvalidStart);
        host.HasArrived.Should().BeFalse();
        context.Guides.Scheduler.RetainedRequestCount.Should().Be(0);
        context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);
    }

    [Theory]
    [InlineData("before")]
    [InlineData("partial")]
    [InlineData("exact")]
    [InlineData("landing")]
    public void RawChangeInvalidatesSideViewProgressWithoutRollingBackAcceptedPose(string timing)
    {
        using var context = GuidedStepScene();
        var speed = timing == "partial" ? Fixed64.Two : (Fixed64)4;
        using var host = new Host(context, settings: NavigationMotorSettings2D.SideView(speed, (Fixed64)4));
        host.Sample(SupportAt(Vector2d.Zero));
        host.RefreshSupport();
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        Step(context, host, default);
        if (timing == "landing")
        {
            // Reach the bend and the first three crossing substeps. The last request is the high anchor.
            for (int i = 0; i < 4; i++)
            {
                context.Simulate();
                host.PrepareFrameMotion();
                host.Accept(host.Request.Target.Center, SupportAt(host.Request.Target.Center));
                host.CommitFrameMotion();
                context.LateSimulate();
            }
        }
        if (timing == "before")
            ChangeWorld();
        context.Simulate();
        host.PrepareFrameMotion();
        if (timing != "before")
            host.OnRead = ChangeWorld;
        var target = host.Request.Target.Center;
        host.Accept(target, SupportAt(target));
        host.CommitFrameMotion();
        context.LateSimulate();
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Stale);
        host.Pose.Center.Should().Be(target);
        host.HasArrived.Should().BeFalse();
        context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);
        if (timing == "landing")
        {
            host.Pose.Center.Should().Be(HighAnchor);
            host.OnRead = null;
            Step(context, host, default);
            host.GuidanceStatus.Should().Be(NavigationGuideStatus.Success);
            host.HasArrived.Should().BeTrue();
        }

        void ChangeWorld() => context.World.TryAddGrid(
            new GridConfiguration(new Vector3d(20, 0, 20), new Vector3d(21, 1, 21)), out _).Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GuidedSlopeUsesTheExactSweepOrProvesTheOneRawUphillStep(bool tiny)
    {
        using var context = GuidedStepScene(slope: true);
        context.Pathing.ResolveSideViewAnchor(GuidedAddress(0), Profile, SideViewPolicy, SideViewBudget, out var start)
            .Should().Be(NavigationGuideStatus.Success);
        context.Pathing.ResolveSideViewAnchor(GuidedAddress(1), Profile, SideViewPolicy, SideViewBudget, out var end)
            .Should().Be(NavigationGuideStatus.Success);
        var speed = tiny ? Fixed64.FromRaw(16) : (Fixed64)32;
        using var host = new Host(context, pose: new NavigationPose2D(start, Fixed64.Zero),
            settings: NavigationMotorSettings2D.SideView(speed, (Fixed64)4));
        host.Sample(Ground);
        host.RefreshSupport();
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        Step(context, host, default);
        Step(context, host, default);
        host.Pose.Center.Should().Be(tiny ? start + Vector2d.Forward * Fixed64.MinIncrement : end);
        host.HasArrived.Should().Be(!tiny);
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Success);
        if (tiny)
        {
            context.SetFrameRate(64);
            Step(context, host, default);
            host.Pose.Center.Should().Be(start + Vector2d.Forward * Fixed64.MinIncrement);
            host.GuidanceStatus.Should().Be(NavigationGuideStatus.Pending);
            context.SetFrameRate(16);
            Step(context, host, default);
            host.Pose.Center.Should().Be(start + new Vector2d(Fixed64.MinIncrement, Fixed64.MinIncrement));
            host.GuidanceStatus.Should().Be(NavigationGuideStatus.Success);
        }
    }

    [Fact]
    public void ZeroSpeedHoldsAnAnchorAndDisplacementCannotRestartAnUnprovedStage()
    {
        using var context = GuidedStepScene();
        using var host = new Host(context,
            settings: NavigationMotorSettings2D.SideView(Fixed64.Zero));
        host.Sample(Ground);
        host.RefreshSupport();
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        Step(context, host, default);
        context.Simulate();
        host.PrepareFrameMotion();
        host.Request.Target.Center.Should().Be(Vector2d.Zero);
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Pending);
        host.Accept(Vector2d.Right, Ground);
        host.CommitFrameMotion();
        context.LateSimulate();
        Step(context, host, default);
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.InvalidStart);
        host.Pose.Center.Should().Be(Vector2d.Right);
    }

    [Fact]
    public void AcceptedManualJumpReleasesTheSideViewGuideBeforeFreeMotion()
    {
        using var context = GuidedStepScene();
        using var host = new Host(context);
        host.Sample(Ground);
        host.RefreshSupport();
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        context.Simulate();
        host.PrepareFrameMotion(new TrekRequest2D(null, true));
        host.Request.Target.Center.Y.Should().Be(Fixed64.FromFraction(3, 16));
        host.Accept(host.Request.Target.Center, null);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.GuidanceStatus.Should().BeNull();
        context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ControlledDescentAtABendOnlyCancelsGuidanceForAnExplicitMove(bool manual, bool gradual)
    {
        using var context = GuidedStepScene();
        using var host = new Host(context);
        host.Sample(SupportAt(Vector2d.Zero));
        host.RefreshSupport();
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        Step(context, host, default);
        context.Simulate();
        host.PrepareFrameMotion();
        host.Request.Target.Center.Should().Be(Bend);
        host.Accept(Bend, null);
        host.CommitFrameMotion();
        context.LateSimulate();

        // Block the entire descent at the bend. The guide survives, but the motor gains no falling speed.
        host.SetLocomotionProfile(new LocomotionProfile2D(NavigationMotorSettings2D.SideView(Fixed64.Zero, Settings.JumpSpeed)));
        context.Simulate();
        host.PrepareFrameMotion();
        var fallingTarget = Bend - Vector2d.Forward * Fixed64.FromFraction(1, 16);
        host.Request.Target.Center.Should().Be(fallingTarget);
        host.Accept(Bend, null);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Pending);
        host.Motor.Handler.Fall!.IsFalling.Should().BeFalse();

        host.SetLocomotionProfile(new LocomotionProfile2D(Settings)
            .WithMove(gradual ? new MoveLocomotion2D((Fixed64)64, Fixed64.One, maxAirSpeed: Fixed64.Zero) : null)
            .WithControlledDescent(Fixed64.One, (Fixed64)4, Fixed64.Zero));
        var input = new TrekRequest2D(manual ? -Vector2d.Right : null, false).WithControlledDescent();
        Step(context, host, input);
        var expected = manual ? fallingTarget - Vector2d.Right * Fixed64.Quarter : Bend + Vector2d.Right * Fixed64.Quarter;
        host.Request.Target.Center.Should().Be(expected);
        host.Pose.Center.Should().Be(expected);
        host.Facing.Should().Be(manual ? -Vector2d.Right : Vector2d.Right);
        if (manual)
        {
            host.GuidanceStatus.Should().BeNull();
            // After one accepted fall, controlled descent suppresses horizontal input.
            Step(context, host, input);
            host.Motor.Handler.Fall!.IsControlledDescending.Should().BeTrue();
            host.Pose.Center.Should().Be(expected - Vector2d.Forward * Fixed64.FromFraction(1, 16));
        }
        else
            host.GuidanceStatus.Should().Be(NavigationGuideStatus.Success);
        context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(manual ? 0 : 1);
    }

    [Fact]
    public void SideViewStartRequiresTheExactSupportedAnchorInTheBoundPlane()
    {
        using var context = GuidedStepScene();
        using var host = new Host(context);
        ApplySideView(host).Should().Be(NavigationGuideStatus.InvalidStart);
        host.Sample(Ground);
        host.RefreshSupport();
        host.ApplySideViewGuidedTrekRequest(default, GuidedAddress(1), SideViewPolicy, PathAlgorithm.AStar, SideViewBudget)
            .Should().Be(NavigationGuideStatus.InvalidStart);
        host.ApplySideViewGuidedTrekRequest(new NavigationCellAddress("missing", default), GuidedAddress(1),
            SideViewPolicy, PathAlgorithm.AStar, SideViewBudget).Should().Be(NavigationGuideStatus.NoMap);
        var other = new GridConfiguration(new Vector3d(10, 0, -1), new Vector3d(11, 1, 1));
        context.World.TryAddGrid(other, out _).Should().BeTrue();
        PublishGuidedMap(context, new NavigationMapBuilder("other", other).SetPlanarLayer(NavigationMode2D.SideView,
            0, Fixed64.Zero).Build(), 3);
        host.ApplySideViewGuidedTrekRequest(new NavigationCellAddress("other", default), GuidedAddress(1),
            SideViewPolicy, PathAlgorithm.AStar, SideViewBudget).Should().Be(NavigationGuideStatus.InvalidStart);
        Step(context, host, new TrekRequest2D(Vector2d.Right, false));
        ApplySideView(host).Should().Be(NavigationGuideStatus.InvalidStart);
        context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void SideViewStartRejectsAReplacementOfTheBoundSelectedLayer()
    {
        using var context = GuidedStepScene(embedding: Fixed64.Half);
        using var host = new Host(context);
        host.Sample(Ground);
        host.RefreshSupport();
        var removal = new NavigationMapRemoveOperation("side", 3, context.FrameCount + 1);
        context.Pathing.Admit(removal).Should().BeTrue();
        for (int i = 0; i < 8; i++) { context.Simulate(); context.LateSimulate(); }
        removal.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        PublishGuidedMap(context, GuidedMap(GuidedGrid, 0, Fixed64.Half), 4, 2);
        var source = new NavigationCellAddress("side", new VoxelIndex(0, 0, 1));
        var target = new NavigationCellAddress("side", new VoxelIndex(1, 0, 1));
        context.Pathing.ResolveSideViewAnchor(source, Profile, SideViewPolicy, SideViewBudget, out var center)
            .Should().Be(NavigationGuideStatus.Success);
        center.Should().Be(host.Pose.Center);
        host.ApplySideViewGuidedTrekRequest(source, target, SideViewPolicy, PathAlgorithm.AStar, SideViewBudget)
            .Should().Be(NavigationGuideStatus.Stale);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SideViewTrekRequiresSolidSideViewProfile(bool sideView)
    {
        var mode = sideView ? NavigationMode2D.SideView : NavigationMode2D.TopDown;
        using var context = Scene(mode);
        var profile = new NavigationAgentProfile2D(mode, Fixed64.Quarter, Fixed64.Zero, Fixed64.Zero,
            Fixed64.Zero, sideView ? Fixed64.Half : Fixed64.Zero, TraversalMedia.Gas,
            TraversalCapability.None);
        using var host = new Host(context, profile, sideView ? Settings : default(NavigationMotorSettings2D),
            medium: TraversalMedium.Gas);
        ApplySideView(host).Should().Be(NavigationGuideStatus.InvalidProfile);
        host.GuidanceStatus.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScheduledSideViewRequiresTheSameGroundedOriginOnTransfer(bool stale)
    {
        using var context = GuidedStepScene();
        using var host = new Host(context);
        host.Sample(Ground);
        host.RefreshSupport();
        host.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        ApplySideView(host).Should().Be(NavigationGuideStatus.Pending);
        context.Simulate();
        host.PrepareFrameMotion();
        host.Accept(Vector2d.Zero, stale ? Ground : null);
        host.CommitFrameMotion();
        context.LateSimulate();
        if (stale)
            context.World.TryAddGrid(new GridConfiguration(new Vector3d(20, 0, 20), new Vector3d(21, 1, 21)), out _)
                .Should().BeTrue();
        for (int frame = 0; frame < 128 && host.GuidanceStatus == NavigationGuideStatus.Pending; frame++)
        {
            context.Simulate();
            host.PrepareFrameMotion();
            host.Accept(Vector2d.Zero, stale ? Ground : null);
            host.CommitFrameMotion();
            context.LateSimulate();
        }
        host.GuidanceStatus.Should().Be(stale ? NavigationGuideStatus.Stale : NavigationGuideStatus.InvalidStart);
        host.Pose.Center.Should().Be(Vector2d.Zero);
        context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void SideViewGuideWaitsAtTheAnchorThenAcceleratesAlongTheCertifiedLeg()
    {
        using var context = GuidedStepScene(flat: true);
        var profile = new LocomotionProfile2D(Settings).WithMove(
            new MoveLocomotion2D((Fixed64)16, (Fixed64)8, (Fixed64)8, (Fixed64)4));
        var start = new NavigationPose2D(-Vector2d.Right * Fixed64.FromFraction(1, 16), Fixed64.Zero);
        using var host = new Host(profile, context, pose: start);
        host.Sample(new NavigationSupport2D(-Vector2d.Forward * Fixed64.Half, Vector2d.Forward, Fixed64.Zero));
        host.RefreshSupport();
        Step(context, host, new TrekRequest2D(Vector2d.Right, false));
        host.Pose.Center.Should().Be(Vector2d.Zero);
        host.Velocity.Should().Be(Vector2d.Right);

        // With no route yet, manual braking would coast past the required source anchor.
        host.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        ApplySideView(host).Should().Be(NavigationGuideStatus.Pending);
        for (int i = 0; i < 128 && host.GuidanceStatus == NavigationGuideStatus.Pending; i++)
        {
            Step(context, host, default);
            host.Pose.Center.Should().Be(Vector2d.Zero);
            host.Velocity.Should().Be(Vector2d.Zero);
        }
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Success);
        foreach (int sixteenths in new[] { 1, 3, 6, 10, 14, 16 })
        {
            Step(context, host, default);
            host.Pose.Center.Should().Be(Vector2d.Right * Fixed64.FromFraction(sixteenths, 16));
            host.HasArrived.Should().Be(sixteenths == 16);
        }
        Step(context, host, default);
        host.Pose.Center.Should().Be(Vector2d.Right);
        host.Velocity.Should().Be(Vector2d.Zero);
    }

    [Fact]
    public void RestoredScheduledSideViewTrekRetriesWhenSupportReturnsAfterTransfer()
    {
        using var context = GuidedStepScene(flat: true);
        using var host = new Host(context);
        host.Sample(Ground);
        host.RefreshSupport();
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        host.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        object payload = SerializationUtility.SerializeRecord(host, false);
        SerializationUtility.PopulateRecord(host, payload, false);
        host.Sample(Ground);
        host.RefreshSupport();

        var scheduler = context.Guides.Scheduler;
        AdvanceWhileUnsupported();
        scheduler.RetainedRequestCount.Should().Be(1);
        for (int frame = 0; frame < 128 && scheduler.RetainedRequestCount != 0; frame++)
            AdvanceWhileUnsupported();
        scheduler.RetainedRequestCount.Should().Be(0);
        context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Pending);
        AdvanceWhileUnsupported();
        scheduler.RetainedRequestCount.Should().Be(0);

        host.Sample(Ground);
        host.RefreshSupport();
        host.IsGrounded.Should().BeTrue();
        Step(context, host, default);
        scheduler.RetainedRequestCount.Should().Be(1);
        for (int frame = 0; frame < 128 && !host.HasArrived; frame++)
            Step(context, host, default);
        host.HasArrived.Should().BeTrue();
        host.Pose.Center.Should().Be(Vector2d.Right);
        scheduler.RetainedRequestCount.Should().Be(0);

        void AdvanceWhileUnsupported()
        {
            context.Simulate();
            host.PrepareFrameMotion();
            host.Accept(Vector2d.Zero, null);
            host.CommitFrameMotion();
            context.LateSimulate();
        }
    }

    [Fact]
    public void SideViewStopsFollowingAContinuousLegThatLosesSupport()
    {
        using var context = GuidedStepScene(flat: true);
        using var host = new Host(context);
        host.Sample(Ground);
        host.RefreshSupport();
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        Step(context, host, default);
        context.Simulate();
        host.PrepareFrameMotion();
        var accepted = host.Request.Target.Center;
        accepted.Should().Be(new Vector2d(Fixed64.Quarter, Fixed64.Zero));
        host.Accept(accepted, null);
        host.CommitFrameMotion();
        context.LateSimulate();
        context.Simulate();
        host.PrepareFrameMotion();
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.InvalidStart);
        host.Request.Target.Center.Should().Be(new Vector2d(accepted.X, -Fixed64.FromFraction(1, 16)));
    }

    [Fact]
    public void SideViewStageReadClearsOutputAfterLeaseRelease()
    {
        using var context = GuidedStepScene();
        context.Guides.RequestSideViewGuide(GuidedAddress(0), GuidedAddress(1), Profile, SideViewPolicy,
            PathAlgorithm.AStar, SideViewBudget, out var acquired).Should().Be(NavigationGuideStatus.Success);
        using var guide = acquired;
        var route = guide.RouteLease;
        route.GetSideViewStage(out _, out _).Should().Be(NavigationGuideStatus.Success);
        guide.Dispose();
        route.GetSideViewStage(out var source, out var target).Should().Be(NavigationGuideStatus.Stale);
        source.Address.Should().Be(default(NavigationCellAddress));
        target.Address.Should().Be(default(NavigationCellAddress));
        default(NavigationGuideLease).GetSideViewStage(out _, out _).Should().Be(NavigationGuideStatus.Stale);
    }

    private static NavigationGuideStatus ApplySideView(Host host, bool descending = false,
        PathAlgorithm algorithm = PathAlgorithm.AStar) =>
        host.ApplySideViewGuidedTrekRequest(GuidedAddress(descending ? 1 : 0), GuidedAddress(descending ? 0 : 1),
            SideViewPolicy, algorithm, SideViewBudget);

    private static NavigationCellAddress GuidedAddress(int x) => new("side", new VoxelIndex(x, 1, 1));

    private static NavigationSupport2D? SupportAt(Vector2d center) =>
        center == Vector2d.Zero || center == HighAnchor
            ? new NavigationSupport2D(new Vector2d(center.X, center.Y - Fixed64.Half), Vector2d.Forward, Fixed64.One)
            : null;

    private static readonly GridConfiguration GuidedGrid = new(new Vector3d(0, 0, -1), new Vector3d(1, 1, 1));

    private static TrailblazerWorldContext GuidedStepScene(bool slope = false, bool flat = false, Fixed64? embedding = null) =>
        GuidedScene(GuidedMap(GuidedGrid, 1, embedding ?? Fixed64.One, slope, flat));

    private static TrailblazerWorldContext GuidedScene(NavigationMap map)
    {
        var context = TrailblazerWorldContext.CreateOwned(settings: PlanarSchedulingTestSettings.Create());
        context.SetFrameRate(16);
        context.Forces.GravityForce = (Fixed64)16;
        context.World.TryAddGrid(GuidedGrid, out _).Should().BeTrue();
        var policy = new NavigationAreaPolicy(SideViewPolicy, new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        context.Pathing.Admit(new NavigationAreaPolicyCommitOperation(policy, 1, 1)).Should().BeTrue();
        PublishGuidedMap(context, map, 2);
        return context;
    }

    private static NavigationMap GuidedMap(GridConfiguration grid, int layer, Fixed64 embedding,
        bool slope = false, bool flat = false)
    {
        var solid = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None, default,
            Fixed64.Zero, Fixed64.One, Fixed64.Two);
        var air = new NavigationCell(TraversalMedia.Gas, TraversalCapability.None, default,
            Fixed64.Zero, Fixed64.Zero, Fixed64.Zero);
        var low = new VoxelIndex(0, layer, 1);
        var high = new VoxelIndex(1, layer, 1);
        Fixed64 highStart = flat ? -Fixed64.Half : -Fixed64.Quarter;
        return new NavigationMapBuilder("side", grid).SetPlanarLayer(NavigationMode2D.SideView, layer, embedding)
            .AddCell(low, solid).AddCell(high, solid)
            .AddCell(new VoxelIndex(0, layer, 2), air).AddCell(new VoxelIndex(1, layer, 2), air)
            .AddPlanarSupport(low, new(-Fixed64.Half, -Fixed64.Half),
                new(Fixed64.Half, slope ? -Fixed64.Quarter : -Fixed64.Half))
            .AddPlanarSupport(high, new(Fixed64.Half, highStart),
                new(Fixed64.One + Fixed64.Half, slope ? Fixed64.Zero : highStart)).Build();
    }

    private static void PublishGuidedMap(TrailblazerWorldContext context, NavigationMap map, long sequence, long version = 1)
    {
        var operation = new NavigationMapCommitOperation(new PreparedNavigationMap(map, version),
            OverlayReplacementPolicy.Clear, sequence, context.FrameCount + 1);
        context.Pathing.Admit(operation).Should().BeTrue();
        for (int i = 0; i < 8; i++) { context.Simulate(); context.LateSimulate(); }
        operation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
    }
}
