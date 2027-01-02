using System;
using System.Collections.Generic;
using System.Text.Json;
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

public sealed partial class Navigator2DSupportTests
{
    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void VolumeCheckpoint_BeforeFirstCommitRetainsTheSuppliedSource(bool memoryPack)
    {
        using var context = GuidedScene(MediaMap(NavigationMode2D.SideView, TraversalMedium.Gas));
        using var host = MediaHost(context, NavigationMode2D.SideView, TraversalMedium.Gas, Vector2d.Right);
        host.ApplySideViewGuidedTrekRequest(GuidedAddress(1), UpperVolume, SideViewPolicy, PathAlgorithm.AStar,
            MediaBudget).Should().Be(NavigationGuideStatus.Success);
        host.LastCommittedCell.Should().BeNull();
        var saved = SerializationUtility.SerializeRecord(host, memoryPack);
        host.CancelGuidance();
        SerializationUtility.PopulateRecord(host, saved, memoryPack);
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Pending);
        host.LastCommittedCell!.Value.Address.Should().Be(GuidedAddress(1));
        for (int i = 0; i < 12 && !host.HasArrived; i++)
            Step(context, host, default(TrekRequest2D).WithFlightPermission(true));
        host.HasArrived.Should().BeTrue();
        host.LastCommittedCell!.Value.Address.Should().Be(UpperVolume);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void VolumeCheckpoint_ArrivalSurvivesRemovalOfTheMapLeftInFlight(bool memoryPack)
    {
        var air = new NavigationCell(TraversalMedia.Gas, TraversalCapability.Fly, default,
            Fixed64.Zero, Fixed64.One, Fixed64.Two);
        using var context = GuidedScene(new NavigationMapBuilder("side", GuidedGrid)
            .SetPlanarLayer(NavigationMode2D.SideView, 1, Fixed64.One).SetDefaultCell(air).Build());
        var east = new GridConfiguration(new Vector3d(2, 0, -1), new Vector3d(3, 1, 1));
        context.World.TryAddGrid(east, out var eastIndex).Should().BeTrue();
        PublishGuidedMap(context, new NavigationMapBuilder("east", east)
            .SetPlanarLayer(NavigationMode2D.SideView, 1, Fixed64.One).SetDefaultCell(air).Build(), 3);
        var destination = new NavigationCellAddress("east", new VoxelIndex(0, 1, 1));
        using var host = MediaHost(context, NavigationMode2D.SideView, TraversalMedium.Gas, Vector2d.Right);
        host.ApplySideViewGuidedTrekRequest(GuidedAddress(1), destination, SideViewPolicy, PathAlgorithm.AStar,
            MediaBudget).Should().Be(NavigationGuideStatus.Success);
        for (int i = 0; i < 16 && !host.HasArrived; i++)
            Step(context, host, default(TrekRequest2D).WithFlightPermission(true));
        host.HasArrived.Should().BeTrue();
        host.LastCommittedCell!.Value.Address.Should().Be(destination);

        var initial = new NavigationMotionResult2D(new NavigationPose2D(Vector2d.Right, default), NavigationSupportStatus.NoSupport);
        using var direct = new NavSteering2D(context, "side", Guid.Parse("cd33a394-a568-4dba-9bb3-b343224a56be"),
            initial, host.NavigationProfile, TraversalMedium.Gas);
        Assert.Equal(NavigationGuideStatus.Success, direct.ApplySideViewGuidedTrekRequest(GuidedAddress(1), destination,
            SideViewPolicy, PathAlgorithm.AStar, MediaBudget));
        for (int i = 0; i < 16 && !direct.HasArrived; i++)
        {
            context.Simulate();
            var target = direct.Simulate(Fixed64.Quarter, canFly: true);
            direct.LateSimulate(new NavigationMotionResult2D(new NavigationPose2D(target, default), NavigationSupportStatus.NoSupport));
            context.LateSimulate();
        }
        Assert.True(direct.HasArrived);

        var removal = new NavigationMapRemoveOperation("side", 4, context.FrameCount + 1);
        context.Pathing.Admit(removal).Should().BeTrue();
        for (int i = 0; i < 8; i++) { context.Simulate(); context.LateSimulate(); }
        removal.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        var checkpoint = SerializationUtility.SerializeRecord(direct, memoryPack);
        direct.CancelGuidance();
        SerializationUtility.PopulateRecord(direct, checkpoint, memoryPack);
        Assert.True(direct.HasArrived);
        Assert.Equal(host.Pose.Center, direct.Pose.Center);
        // External motion can leave all published cells. Keep the last certified source.
        context.Simulate();
        direct.Simulate(Fixed64.Zero);
        direct.LateSimulate(new NavigationMotionResult2D(new NavigationPose2D(Vector2d.Right * (Fixed64)20, default),
            NavigationSupportStatus.NoSupport));
        context.LateSimulate();
        Assert.Equal(NavigationStepOutcome.Deflected, direct.LastStepOutcome);
        var saved = SerializationUtility.SerializeRecord(host, memoryPack);
        host.CancelGuidance();
        host.HasArrived.Should().BeFalse();
        SerializationUtility.PopulateRecord(host, saved, memoryPack);
        host.HasArrived.Should().BeTrue();
        host.CurrentMedium.Should().Be(TraversalMedium.Gas);
        host.LastCommittedCell!.Value.Address.Should().Be(destination);
        host.LastCommittedCell.Value.Medium.Should().Be(TraversalMedium.Gas);
        Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, host)).GridIndex.Should().Be(eastIndex);
    }

    [Theory]
    [InlineData(false, NavigationMode2D.SideView, TraversalMedium.Liquid)]
    [InlineData(false, NavigationMode2D.TopDown, TraversalMedium.Gas)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, NavigationMode2D.SideView, TraversalMedium.Liquid)]
    [InlineData(true, NavigationMode2D.TopDown, TraversalMedium.Gas)]
#endif
    public void VolumeCheckpoint_RebindsFromAcceptedCellAndPreservesTheRequestedLanding(
        bool memoryPack, NavigationMode2D mode, TraversalMedium medium)
    {
        bool side = mode == NavigationMode2D.SideView;
        var home = GuidedAddress(0);
        var entry = GuidedAddress(1);
        var contact = medium == TraversalMedium.Liquid ? NavigationWaterContact2D.SideView(Fixed64.Two) : NavigationWaterContact2D.Dry;
        var permission = default(TrekRequest2D).WithFlightPermission(medium == TraversalMedium.Gas);
        using var sourceContext = GuidedScene(MediaMap(mode, medium));
        using var source = MediaHost(sourceContext, mode, medium, Vector2d.Right + Vector2d.Forward);
        source.Result = Sample(source.Pose);
        source.RefreshSupport();
        RequestMediaRoute(source, UpperVolume, home, TraversalMedium.Solid, PathAlgorithm.AStar)
            .Should().Be(NavigationGuideStatus.Success);
        // Cross into the new cell without reaching its canonical center.
        var checkpoint = Vector2d.Right + Vector2d.Forward * Fixed64.Quarter;
        for (int i = 0; i < 8 && source.Pose.Center != checkpoint; i++)
            Advance(sourceContext, source);
        source.Pose.Center.Should().Be(checkpoint);
        source.LastCommittedCell!.Value.Address.Should().Be(entry);
        var saved = SerializationUtility.SerializeRecord(source, memoryPack);

        using var context = GuidedScene(MediaMap(mode, medium));
        using var actor = MediaHost(context, mode);
        actor.Result = side ? new NavigationMotionResult2D(actor.Pose, NavigationSupportStatus.Found, Ground)
            : new NavigationMotionResult2D(actor.Pose, NavigationSupportStatus.NotApplicable);
        actor.RefreshSupport();
        RequestMediaRoute(actor, home, entry, medium, PathAlgorithm.AStar).Should().Be(NavigationGuideStatus.Success);
        for (int i = 0; i < 8 && !actor.PendingTransition.HasValue; i++)
        {
            context.Simulate();
            actor.Simulate();
            actor.LateSimulate();
            context.LateSimulate();
        }
        var prior = actor.PendingTransition!.Value;
        var priorCell = actor.LastCommittedCell;
        int notifications = 0;
        actor.CommittedCellChanged += _ => notifications++;
        foreach (var invalid in new[]
        {
            SerializationUtility.SetPayloadValue(saved, memoryPack, false, "Trek", "AllowTransitions"),
            SerializationUtility.SetPayloadValue(saved, memoryPack, true, "Trek", "Arrived")
        })
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(actor, invalid, memoryPack));
            actor.CurrentMedium.Should().Be(TraversalMedium.Solid);
            actor.Pose.Center.Should().Be(Vector2d.Zero);
            actor.PendingTransition!.Value.Should().Be(prior);
            actor.LastCommittedCell.Should().Be(priorCell);
        }

        SerializationUtility.PopulateRecord(actor, saved, memoryPack);
        notifications.Should().Be(0);
        actor.CurrentMedium.Should().Be(medium);
        actor.LastCommittedCell!.Value.Medium.Should().Be(medium);
        actor.LastCommittedCell.Value.Address.Should().Be(entry);
        actor.Pose.Should().Be(source.Pose);
        actor.CompletePendingTransition(prior).Should().Be(NavigationGuideStatus.Stale);
        actor.GuidanceStatus.Should().Be(NavigationGuideStatus.Pending);
        actor.Result = Sample(actor.Pose);
        actor.RefreshSupport();
        for (int i = 0; i < 16 && !actor.PendingTransition.HasValue; i++)
            Advance(context, actor);
        var landing = actor.PendingTransition!.Value;
        landing.SourceAddress.Should().Be(entry);
        landing.SourceMedium.Should().Be(medium);
        landing.DestinationAddress.Should().Be(home);
        landing.DestinationMedium.Should().Be(TraversalMedium.Solid);
        actor.Pose.Center.Should().Be(Vector2d.Right);

        NavigationMotionResult2D Sample(NavigationPose2D pose) =>
            new(pose, side ? NavigationSupportStatus.NoSupport : NavigationSupportStatus.NotApplicable, water: contact);

        void Advance(TrailblazerWorldContext simulation, Host host)
        {
            simulation.Simulate();
            host.Simulate(permission);
            host.Result = Sample(host.Request.Target);
            host.LateSimulate();
            simulation.LateSimulate();
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void HeldJumpResumesInTheMotorChildAndRequiresMatchingTuning(bool memoryPack)
    {
        using var context = Scene();
        using var restoredContext = Scene();
        var profile = JumpProfile(Settings).WithMove().WithControlledDescent(Fixed64.One, Fixed64.Two);
        var targetProfile = profile.CreateForActor();
        using var source = new Host(profile, context);
        using var restored = new Host(targetProfile.WithJump(), restoredContext);
        source.Sample(Ground);
        source.RefreshSupport();
        Step(context, source, new TrekRequest2D(null, true));
        source.Sample(null);
        source.RefreshSupport();
        var hold = default(TrekRequest2D).WithJumpHeld().WithControlledDescent();
        Step(context, source, hold);
        Step(restoredContext, restored, default);
        Step(restoredContext, restored, default);
        var snapshot = SerializationUtility.SerializeRecord(source, memoryPack);
        var before = restored.Pose;
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(restored, snapshot, memoryPack));
        restored.Pose.Should().Be(before);
        restored.SetLocomotionProfile(targetProfile);
        var damaged = SerializationUtility.RemovePayloadEntry(snapshot, memoryPack, "Motor", "Jump", "JumpStartTime");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(restored, damaged, memoryPack));
        restored.Pose.Should().Be(before);
        restored.Motor!.Handler.IsHoldingJump.Should().BeFalse();
        restored.Motor.Handler.IsCoolingDown.Should().BeFalse();
        SerializationUtility.PopulateRecord(restored, snapshot, memoryPack);
        restored.Motor.Handler.Move.Should().BeSameAs(targetProfile.Move);
        restored.Motor.Handler.Jump.Should().BeSameAs(targetProfile.Jump);
        restored.Motor.Handler.IsHoldingJump.Should().BeTrue();
        restored.Motor.Handler.IsCoolingDown.Should().BeTrue();
        for (int i = 2; i <= 9; i++)
        {
            Step(context, source, hold);
            Step(restoredContext, restored, hold);
            restored.Pose.Should().Be(source.Pose);
            restored.Velocity.Y.Should().Be(i <= 4 ? (Fixed64)4 : (Fixed64)(8 - i));
            restored.Motor.Handler.IsCoolingDown.Should().Be(i < 8 || i == 9);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NavigatorRecordsTurningAndMotorOnceAsSiblingModules(bool controlledDescent)
    {
        using var context = Scene();
        var profile = new LocomotionProfile2D(Settings);
        if (controlledDescent)
            profile = profile.WithControlledDescent(Fixed64.One, (Fixed64)4);
        using var host = new Host(profile, context);
        host.Sample(Ground);
        host.RefreshSupport();
        Step(context, host, new TrekRequest2D(-Vector2d.Right, true));

        using var document = JsonDocument.Parse((string)SerializationUtility.SerializeRecord(host, useMemoryPack: false));
        var root = document.RootElement;
        root.GetProperty("SchemaVersion").GetInt32().Should().Be(8);
        root.GetProperty("Turning").GetProperty("PlanarTurnSchemaVersion").GetInt32().Should().Be(2);
        root.GetProperty("FaceMovement").GetBoolean().Should().BeTrue();
        var motor = root.GetProperty("Motor");
        motor.GetProperty("SchemaVersion").GetInt32().Should().Be(18);
        motor.TryGetProperty("Turning", out _).Should().BeFalse();
        motor.TryGetProperty("FaceMovement", out _).Should().BeFalse();
        motor.TryGetProperty("TurnRateRadians", out _).Should().BeFalse();
        foreach (string field in new[] { "Center", "Velocity", "Facing", "VerticalVelocity", "JumpCount" })
        {
            motor.TryGetProperty(field, out _).Should().BeTrue();
            root.TryGetProperty(field, out _).Should().BeFalse();
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void SideViewMoveSnapshotResumesVoluntarySpeedWithoutReplayingCarrierTravel(bool memoryPack)
    {
        using var sourceContext = Scene();
        using var targetContext = Scene();
        using var source = new Host(ProfileFor(Fixed64.Zero), sourceContext);
        var carrier = new NavigationCarrier2D(7, 11, default, default);
        source.Sample(new NavigationSupport2D(default, Vector2d.Forward, default, carrier));
        source.RefreshSupport();
        source.CarrierPose = new NavigationPose2D(Vector2d.Right * Fixed64.Quarter, default);
        var left = new TrekRequest2D(-Vector2d.Right, false);
        sourceContext.Simulate();
        source.Simulate(left);
        source.Accept(source.Request.Target.Center, Ground);
        source.LateSimulate();
        sourceContext.LateSimulate();
        source.Velocity.Should().Be(Vector2d.Right * (Fixed64)3);
        source.Motor!.Handler.MoveVelocity.Should().Be(-Vector2d.Right);
        object payload = SerializationUtility.SerializeRecord(source, memoryPack);

        // The absent air cap and an explicit zero are different even while the saved actor is grounded.
        using var target = new Host(ProfileFor(null), targetContext);
        target.Sample(Ground);
        target.RefreshSupport();
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, payload, memoryPack));
        target.Pose.Center.Should().Be(Vector2d.Zero);
        target.Motor!.Handler.MoveVelocity.Should().Be(Vector2d.Zero);
        target.IsGrounded.Should().BeTrue();
        target.SetLocomotionProfile(ProfileFor(Fixed64.Zero));
        SerializationUtility.PopulateRecord(target, payload, memoryPack);
        target.Velocity.Should().Be(source.Velocity);
        target.Motor.Handler.MoveVelocity.Should().Be(-Vector2d.Right);
        target.Sample(Ground);
        target.RefreshSupport();
        Step(sourceContext, source, left);
        Step(targetContext, target, left);
        target.Pose.Should().Be(source.Pose);
        target.Velocity.Should().Be(-Vector2d.Right * Fixed64.Two);

        static LocomotionProfile2D ProfileFor(Fixed64? airSpeed) => new LocomotionProfile2D(Settings)
            .WithMove(new MoveLocomotion2D((Fixed64)16, (Fixed64)8, maxAirSpeed: airSpeed));
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void TopDownPopulationReplaysTheAcceptedTurnAndSilentlyRebuildsOccupancy(bool memoryPack)
    {
        using var sourceContext = Scene(NavigationMode2D.TopDown);
        using var targetContext = Scene(NavigationMode2D.TopDown);
        using var incompatibleContext = Scene();
        var profile = new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Quarter,
            Fixed64.Zero, Fixed64.Zero, Fixed64.Zero, Fixed64.Zero,
            TraversalMedia.Solid, TraversalCapability.None);
        var motor = NavigationMotorSettings2D.TopDown(Fixed64.One);
        using var source = new Host(new LocomotionProfile2D(motor), sourceContext, profile);
        using var target = new Host(targetContext, profile, motor);
        using var incompatible = new Host(incompatibleContext);
        source.OccupantGroupId = 9;
        source.FaceMovement = false;
        source.Turning!.Settings = TurnSettings.AngularSpeed(Fixed64.Two);
        source.Turning.RequestTurnDirection(Fixed64.Zero, Vector2d.Forward);
        Turn(sourceContext, source);
        source.Turning.RequestTurnDirection(source.Pose.RotationRadians, -Vector2d.Right, (Fixed64)64);
        targetContext.Simulate();
        targetContext.LateSimulate();
        object payload = SerializationUtility.SerializeRecord(source, memoryPack);
        int notifications = 0;
        target.CommittedCellChanged += _ => notifications++;
        var turning = target.Turning!;
        object turnRecord = SerializationUtility.SerializeRecord(source.Turning, memoryPack);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(turning, turnRecord, memoryPack));
        turning.TargetReached.Should().BeTrue();
        turning.HasPendingTurn.Should().BeFalse();
        SerializationUtility.PopulateRecord(target, payload, memoryPack);
        target.Turning.Should().BeSameAs(turning);
        target.FaceMovement.Should().BeFalse();
        turning.TargetReached.Should().BeFalse();
        turning.HasPendingTurn.Should().BeTrue();
        target.Pose.RotationRadians.Should().Be(Fixed64.FromFraction(1, 8));
        target.OccupantGroupId.Should().Be(9);
        target.LastCommittedCell.Should().Be(source.LastCommittedCell);
        GridOccupantManager.GetOccupiedIndices(targetContext.World, target).Should().ContainSingle();
        notifications.Should().Be(0);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(incompatible, payload, memoryPack));
        // At 16 Hz the first goal finishes on step 13. The successor turns on step 14.
        for (int i = 1; i < 14; i++)
        {
            Turn(sourceContext, source);
            Turn(targetContext, target);
            target.Pose.Should().Be(source.Pose);
            target.Facing.Should().Be(source.Facing);
        }
        target.Pose.RotationRadians.Should().Be(-Fixed64.Pi);
        turning.TargetReached.Should().BeTrue();
        turning.HasPendingTurn.Should().BeFalse();
        notifications.Should().Be(0);

        static void Turn(TrailblazerWorldContext context, Host host)
        {
            context.Simulate();
            host.Simulate();
            host.Result = new NavigationMotionResult2D(host.Request.Target, NavigationSupportStatus.NotApplicable);
            host.LateSimulate();
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, false)]
    [InlineData(true, true)]
#endif
    public void SideViewPopulationReacquiresFromTheRefreshedSupportOwner(bool memoryPack, bool scheduled)
    {
        using var sourceContext = GuidedStepScene(flat: true);
        using var source = new Host(sourceContext);
        source.Sample(FlatSupport(source.Pose.Center));
        source.RefreshSupport();
        var mode = scheduled ? NavigationAcquisitionMode.Scheduled : NavigationAcquisitionMode.Immediate;
        source.ConfigureAcquisitionMode(mode);
        source.ApplySideViewGuidedTrekRequest(GuidedAddress(0), GuidedAddress(1), SideViewPolicy,
            PathAlgorithm.FlowField, SideViewBudget).Should().Be(scheduled ? NavigationGuideStatus.Pending : NavigationGuideStatus.Success);
        var checkpoint = Vector2d.Right * Fixed64.FromFraction(3, 4);
        for (int i = 0; i < 128 && source.Pose.Center != checkpoint; i++)
            Follow(sourceContext, source);
        source.Pose.Center.Should().Be(checkpoint);
        source.HasArrived.Should().BeFalse();
        object payload = SerializationUtility.SerializeRecord(source, memoryPack);

        Replay().Should().Equal(Replay());

        List<(NavigationPose2D Pose, Vector2d Velocity, NavigationGuideStatus? Status, NavigationCellAddress? Changed)> Replay()
        {
            using var context = GuidedStepScene(flat: true);
            using var host = new Host(context);
            while (context.FrameCount < sourceContext.FrameCount)
            {
                context.Simulate();
                context.LateSimulate();
            }
            NavigationCellAddress? changed = null;
            host.CommittedCellChanged += cell => changed = cell?.Address;
            SerializationUtility.PopulateRecord(host, payload, memoryPack);
            host.Pose.Center.Should().Be(checkpoint);
            host.AcquisitionMode.Should().Be(mode);
            host.GuidanceStatus.Should().Be(NavigationGuideStatus.Pending);
            host.Support.Should().BeNull();
            changed.Should().BeNull();
            context.Guides.Scheduler.RetainedRequestCount.Should().Be(0);
            context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);
            if (scheduled)
            {
                context.Simulate();
                host.Simulate();
                host.GuidanceStatus.Should().Be(NavigationGuideStatus.Pending);
                context.Guides.Scheduler.RetainedRequestCount.Should().Be(0);
                host.Accept(checkpoint, null);
                host.LateSimulate();
                context.LateSimulate();
            }
            host.Sample(FlatSupport(checkpoint));
            host.RefreshSupport();
            var replay = new List<(NavigationPose2D, Vector2d, NavigationGuideStatus?, NavigationCellAddress?)>();
            for (int i = 0; i < 128 && !host.HasArrived; i++)
            {
                Follow(context, host);
                replay.Add((host.Pose, host.Velocity, host.GuidanceStatus, changed));
                changed = null;
            }
            host.HasArrived.Should().BeTrue("the reacquired route ended at {0} with {1}", host.Pose.Center,
                host.GuidanceStatus);
            host.Pose.Center.Should().Be(Vector2d.Right);
            context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);
            return replay;
        }

        static NavigationSupport2D FlatSupport(Vector2d center) =>
            new(new Vector2d(center.X, -Fixed64.Half), Vector2d.Forward, Fixed64.One);

        static void Follow(TrailblazerWorldContext context, Host host)
        {
            context.Simulate();
            host.Simulate();
            host.Accept(host.Request.Target.Center, FlatSupport(host.Request.Target.Center));
            host.LateSimulate();
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void LateMalformedTrekPreservesPreparedMotionAndExistingGuide(bool memoryPack)
    {
        using var context = GuidedStepScene(flat: true);
        using var host = new Host(context);
        host.Sample(Ground);
        host.RefreshSupport();
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        Step(context, host, default);
        object payload = SerializationUtility.SerializeRecord(host, memoryPack);
        object differentPose = SerializationUtility.SetPayloadValue<Vector2d?>(payload, memoryPack,
            host.Pose.Center + Vector2d.Right * Fixed64.Quarter, "Motor", "Center");
        object priorSchema = SerializationUtility.SetPayloadValue(differentPose, memoryPack, 1, "SchemaVersion");
        priorSchema = SerializationUtility.SetPayloadValue(priorSchema, memoryPack, Fixed64.Zero, "ArrivalRadius");
        object[] invalidRecords =
        [
            priorSchema,
            SerializationUtility.SetPayloadValue(payload, memoryPack, 0, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 2, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 3, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 4, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 5, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 6, "SchemaVersion"),
            SerializationUtility.RemovePayloadEntry(differentPose, memoryPack, "Medium"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, TraversalMedium.Gas, "Medium"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, "Trailblazer.Navigator", "Kind"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 0, "Layer"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Motor"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 0, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 1, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 2, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 3, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 4, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 5, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 6, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 7, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 8, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 9, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 10, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 11, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 12, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 13, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 14, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 15, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 16, "Motor", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 17, "Motor", "SchemaVersion"),
            SerializationUtility.RemovePayloadEntry(differentPose, memoryPack, "Turning"),
            SerializationUtility.RemovePayloadEntry(differentPose, memoryPack, "FaceMovement"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, 1, "Turning", "PlanarTurnSchemaVersion"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, Fixed64.Zero, "Turning", "Target"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, NavigationMode2D.TopDown, "Turning", "Mode"),
            SerializationUtility.RemovePayloadEntry(differentPose, memoryPack, "Motor", "Forces"),
            SerializationUtility.RemovePayloadEntry(differentPose, memoryPack, "Motor", "Move", "MaxAirSpeed"),
            SerializationUtility.RemovePayloadEntry(differentPose, memoryPack, "Motor", "Fall", "ControlledDescentControlMultiplier"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, "Trailblazer.Navigator2D", "Motor", "Kind"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack,
                host.Motor!.Handler.Profile.Settings.MoveSpeed + Fixed64.One, "Motor", "MaxFastSpeed"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, Fixed64.One, "Motor", "Rotation"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, -1, "Motor", "CarrierId"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, (NavigationAcquisitionMode)127, "AcquisitionMode"),
            SerializationUtility.SetPayloadValue(differentPose, memoryPack, "missing", "AcceptedMap"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 0, "Trek", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 1, "Trek", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 2, "Trek", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 3, "Trek", "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 4, "Trek", "SchemaVersion"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Trek", "DestinationMedium"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, TraversalMedium.Liquid, "Trek", "DestinationMedium"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, -Fixed64.One, "Trek", "ArrivalRadius"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, -1, "Trek", "MaxLookupProbes"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 99L, "Trek", "PolicyRevision"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, -2, "Trek", "MovementGroupId"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, "missing", "Trek", "DestinationMap")
        ];
        host.FaceMovement = false;
        host.Turning!.CanTurn = false;
        host.Turning.RequestTurnDirection(host.Facing, -host.Facing);
        context.Simulate();
        host.Simulate();
        var before = host.Pose;
        var beforeVelocity = host.Velocity;
        var beforeFacing = host.Facing;
        var locomotion = host.Motor.Handler;
        var beforeProfile = locomotion.Profile;
        var priorCell = host.LastCommittedCell;
        var priorCost = host.GuideCost;
        foreach (object invalid in invalidRecords)
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(host, invalid, memoryPack));
            host.Pose.Should().Be(before);
            host.Velocity.Should().Be(beforeVelocity);
            host.Facing.Should().Be(beforeFacing);
            host.FaceMovement.Should().BeFalse();
            host.Turning.CanTurn.Should().BeFalse();
            host.Turning.HasPendingTurn.Should().BeTrue();
            host.Motor.Handler.Profile.Should().Be(beforeProfile);
            host.LastCommittedCell.Should().Be(priorCell);
            host.GuideCost.Should().Be(priorCost);
            context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(1);
        }
        context.Pathing.NavigationGraphStore.MarkSafetyPending();
        try
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(host, payload, memoryPack));
        }
        finally
        {
            context.Pathing.NavigationGraphStore.ClearSafetyPending();
        }
        host.Accept(host.Request.Target.Center, Ground);
        host.LateSimulate();
        context.LateSimulate();
        host.Pose.Center.Should().Be(host.Request.Target.Center);

        context.Simulate();
        host.Simulate();
        SerializationUtility.PopulateRecord(host, payload, memoryPack);
        host.Motor.Handler.Should().BeSameAs(locomotion);
        host.FaceMovement.Should().BeTrue();
        host.Turning.CanTurn.Should().BeTrue();
        host.Turning.HasPendingTurn.Should().BeFalse();
        host.Pose.Should().Be(before);
        host.Support.Should().BeNull();
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Pending);
        context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);
        Assert.Throws<InvalidOperationException>(host.LateSimulate);
        context.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void ChangedPostureAndConsumedJumpRoundTripIntoTheMatchingShell(bool memoryPack)
    {
        using var sourceContext = GuidedStepScene(flat: true);
        using var restoredContext = GuidedStepScene(flat: true);
        using var wrongPostureContext = GuidedStepScene(flat: true);
        var identity = new Guid("ed1398cd-eed6-4dd7-bde4-d18f60625177");
        using var source = new PostureHost(sourceContext, identity: identity);
        var compact = Posture(Fixed64.Zero);
        source.RefreshSupport();
        source.TryReplaceNavigationProfile(compact).Should().Be(NavigationProfileReplacementStatus.Applied);
        source.RefreshSupport();
        TryJump(sourceContext, source);
        source.Velocity.Y.Should().Be((Fixed64)3);
        object payload = SerializationUtility.SerializeRecord(source, memoryPack);
        using var restored = new PostureHost(restoredContext, center: source.Pose.Center, initial: compact, identity: identity);
        using var wrongPosture = new PostureHost(wrongPostureContext, identity: identity);
        restoredContext.Simulate();
        restoredContext.LateSimulate();
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(wrongPosture, payload, memoryPack));
        wrongPosture.NavigationProfile.Should().Be(Profile);
        SerializationUtility.PopulateRecord(restored, payload, memoryPack);
        restored.NavigationProfile.Should().Be(compact);
        restored.HostProfile.Should().Be(compact);
        restored.Pose.Center.Should().Be(restored.HostCenter);
        restored.HostCalls.Should().Be(0);
        restored.RefreshSupport();

        for (int i = 0; i < 2; i++)
        {
            TryJump(sourceContext, source);
            TryJump(restoredContext, restored);
            restored.Pose.Should().Be(source.Pose);
            restored.Velocity.Should().Be(source.Velocity);
            restored.Facing.Should().Be(-Vector2d.Right);
            restored.Velocity.Y.Should().Be((Fixed64)(2 - i));
        }

        static void TryJump(TrailblazerWorldContext context, PostureHost host)
        {
            context.Simulate();
            host.Simulate(new TrekRequest2D(null, true, -Vector2d.Right));
            host.LateSimulate();
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void JumpFromRotatingCarrierReplaysOnlyHorizontalAnchorSpeed(bool memoryPack)
    {
        using var context = Scene();
        using var restoredContext = Scene();
        var profile = new LocomotionProfile2D(Settings).WithPlatform();
        using var host = new Host(profile, context);
        using var restored = new Host(profile.CreateForActor(), restoredContext);
        var radius = Fixed64.FromFraction(1, 8);
        var center = Vector2d.Right * radius;
        var carrier = new NavigationCarrier2D(7, 11, new NavigationPose2D(center, default), -center);
        host.Sample(new NavigationSupport2D(default, Vector2d.Forward, Fixed64.One, carrier));
        host.RefreshSupport();
        host.CarrierPose = new NavigationPose2D(center, Fixed64.Pi / 2);

        // At 16 Hz a quarter turn moves the anchor (+2, -2) units/s. Add (+4, +3) from Move and Jump.
        context.Simulate();
        host.Simulate(new TrekRequest2D(Vector2d.Right, true));
        host.Request.Target.Center.Should().Be(new Vector2d(Fixed64.FromFraction(6, 16), Fixed64.FromFraction(1, 16)));
        host.Motor!.Handler.Platform!.FramePlatformVelocity.Should().Be(Fixed64.Zero);
        host.Accept(host.Request.Target.Center, null);
        host.LateSimulate();
        context.LateSimulate();
        host.Velocity.Should().Be(new Vector2d(6, 1));
        host.Motor.Handler.Platform.FramePlatformVelocity.Should().Be(Fixed64.Two);
        var snapshot = SerializationUtility.SerializeRecord(host, memoryPack);

        restoredContext.Simulate();
        restoredContext.LateSimulate();
        SerializationUtility.PopulateRecord(restored, snapshot, memoryPack);
        restored.Motor!.Handler.Platform!.FramePlatformVelocity.Should().Be(Fixed64.Two);
        restored.Sample(null);
        restored.RefreshSupport();
        var left = new TrekRequest2D(-Vector2d.Right, false);
        Step(context, host, left);
        Step(restoredContext, restored, left);
        restored.Pose.Should().Be(host.Pose);
        restored.Velocity.Should().Be(new Vector2d(-2, 2));
        Step(context, host, default);
        Step(restoredContext, restored, default);
        restored.Pose.Should().Be(host.Pose);
        restored.Velocity.Should().Be(new Vector2d(2, 1));
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void CarrierContinuationRebindsByStableIdAndPoseWithTheRecordedAnchor(bool memoryPack)
    {
        using var context = Scene();
        using var host = new Host(context);
        var prior = new NavigationPose2D(Vector2d.Zero, Fixed64.Pi / 3);
        var anchor = new Vector2d(3, 2);
        host.Sample(new NavigationSupport2D(Vector2d.Zero, Vector2d.Forward, Fixed64.One,
            new NavigationCarrier2D(7, 12, prior, anchor)));
        host.RefreshSupport();
        var payload = SerializationUtility.SerializeRecord(host, memoryPack);
        SerializationUtility.PopulateRecord(host, payload, memoryPack);
        host.Support.Should().BeNull();
        host.Sample(new NavigationSupport2D(Vector2d.Zero, Vector2d.Forward, Fixed64.One,
            new NavigationCarrier2D(7, 11, prior, Vector2d.Zero)));
        host.RefreshSupport();
        host.Support!.Value.Carrier!.Value.LocalAnchor.Should().Be(anchor);
        host.Support.Value.Carrier.Value.Lifetime.Should().Be(11);
        var next = new NavigationPose2D(Vector2d.Right, Fixed64.Pi / 2);
        host.CarrierPose = next;
        Vector2d.TryGetRelativeOffset(next.Center, anchor, next.RotationRadians,
            prior.Center, anchor, prior.RotationRadians, out var expected).Should().BeTrue();
        Step(context, host, new TrekRequest2D(Vector2d.Zero, false));
        host.Pose.Center.Should().Be(expected);

        SerializationUtility.PopulateRecord(host, payload, memoryPack);
        host.Sample(new NavigationSupport2D(Vector2d.Zero, Vector2d.Forward, Fixed64.One,
            new NavigationCarrier2D(7, 11, next, Vector2d.Zero)));
        host.RefreshSupport();
        host.Support!.Value.Carrier!.Value.LocalAnchor.Should().Be(Vector2d.Zero);
        Step(context, host, new TrekRequest2D(Vector2d.Zero, false));
        host.Pose.Center.Should().Be(Vector2d.Zero);

        SerializationUtility.PopulateRecord(host, payload, memoryPack);
        host.Sample(Ground);
        host.RefreshSupport();
        host.Support!.Value.Carrier.Should().BeNull();
    }

    [Fact]
    public void RejectedIncompleteIntentDoesNotProduceAnUnloadableRecord()
    {
        using var context = GuidedStepScene(flat: true);
        using var host = new Host(context);
        host.Sample(Ground);
        host.RefreshSupport();
        host.ApplySideViewGuidedTrekRequest(GuidedAddress(0), default, SideViewPolicy,
            PathAlgorithm.AStar, SideViewBudget).Should().Be(NavigationGuideStatus.InvalidEnd);
        var payload = SerializationUtility.SerializeRecord(host, false);
        SerializationUtility.PopulateRecord(host, payload, false);
        host.GuidanceStatus.Should().BeNull();
        host.HasArrived.Should().BeFalse();
    }

    [Fact]
    public void PopulationRejectsAnOccupiedDestinationBeforeRetiringTheOldTicket()
    {
        using var sourceContext = GuidedStepScene(flat: true);
        using var targetContext = GuidedStepScene(flat: true);
        using var source = new Host(sourceContext, pose: new NavigationPose2D(Vector2d.Right, Fixed64.Zero));
        using var target = new Host(targetContext);
        target.Sample(Ground);
        target.RefreshSupport();
        Step(targetContext, target, new TrekRequest2D(Vector2d.Zero, false));
        target.ApplySideViewGuidedTrekRequest(GuidedAddress(0), GuidedAddress(1), SideViewPolicy,
            PathAlgorithm.AStar, SideViewBudget).Should().Be(NavigationGuideStatus.Success);
        var previous = Assert.Single(GridOccupantManager.GetOccupiedIndices(targetContext.World, target));
        Assert.True(GridOccupantManager.TryGetOccupancyTicket(targetContext.World, target, previous, out var ticket));
        var (grid, voxel) = TestRequire.GridAndVoxelAt(targetContext, new Vector3d(1, 1, 0));
        var blocker = OccupancyFixture.Fill(grid, voxel);

        object payload = SerializationUtility.SerializeRecord(source, false);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, payload, false));
        target.Pose.Center.Should().Be(Vector2d.Zero);
        target.LastCommittedCell!.Value.Address.Should().Be(GuidedAddress(0));
        target.GuidanceStatus.Should().Be(NavigationGuideStatus.Success);
        Assert.True(GridOccupantManager.TryGetOccupancyTicket(targetContext.World, target, previous, out var preserved));
        Assert.Equal(ticket, preserved);

        Assert.True(grid.TryRemoveVoxelOccupant(voxel, blocker));
        SerializationUtility.PopulateRecord(target, payload, false);
        target.Pose.Center.Should().Be(Vector2d.Right);
        target.LastCommittedCell!.Value.Address.Should().Be(GuidedAddress(1));
        GridOccupantManager.GetOccupiedIndices(targetContext.World, target).Should().Equal(voxel.WorldIndex);
    }

    [Fact]
    public void PopulationPreservesDetachedPoseWithoutRetainingItsOldCell()
    {
        using var sourceContext = Scene();
        using var targetContext = Scene();
        var outside = new Vector2d(12, 12);
        using var source = new Host(sourceContext, pose: new NavigationPose2D(outside, Fixed64.Zero));
        using var target = new Host(targetContext);
        target.Sample(Ground);
        target.RefreshSupport();
        Step(targetContext, target, new TrekRequest2D(Vector2d.Zero, false));
        GridOccupantManager.GetOccupiedIndices(targetContext.World, target).Should().ContainSingle();
        var payload = SerializationUtility.SerializeRecord(source, false);
        SerializationUtility.PopulateRecord(target, payload, false);
        target.Pose.Center.Should().Be(outside);
        target.LastCommittedCell.Should().BeNull();
        GridOccupantManager.GetOccupiedIndices(targetContext.World, target).Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReacquisitionAcceptsOnlyTheOpenRoundingStripOfTheWitnessSupport(bool steep)
    {
        using var context = TallSlopeScene(steep, ceiling: false, out var profile);
        var pathing = context.Pathing;
        pathing.TryGetPlanarBinding("side", out var plane).Should().BeTrue();
        var source = TallAddress(0);
        pathing.ResolveSideViewAnchor(source, profile, SideViewPolicy, SideViewBudget, out var anchor)
            .Should().Be(NavigationGuideStatus.Success);
        var witness = new Vector2d(Fixed64.Zero, steep ? -Fixed64.Half : -Fixed64.FromFraction(3, 8));
        var outward = steep ? -Vector2d.Right : Vector2d.Forward;
        var rounded = anchor + outward * Fixed64.MinIncrement;
        Resolve(rounded).Should().Be(NavigationGuideStatus.Success);
        pathing.ValidateSideViewControllerConnector(source, "side", plane, "side", rounded, rounded, anchor, null,
            profile, SideViewPolicy, SideViewBudget, allowRoundedOrigin: true).Should().Be(NavigationGuideStatus.Success);
        Resolve(anchor - outward * Fixed64.MinIncrement).Should().Be(NavigationGuideStatus.InvalidStart);
        Resolve(anchor + outward * Fixed64.FromRaw(3)).Should().Be(NavigationGuideStatus.InvalidStart);

        NavigationGuideStatus Resolve(Vector2d center) => pathing.ResolveSideViewResumeSource("side", plane, "side",
            witness, center, profile, SideViewPolicy, out _, out _);
    }

    [Fact]
    public void ResumeSupportDiscoveryHonorsPublicationAndLookupCapacity()
    {
        using var context = GuidedStepScene(flat: true);
        var pathing = context.Pathing;
        pathing.TryGetPlanarBinding("side", out var plane).Should().BeTrue();
        var witness = new Vector2d(Fixed64.Quarter, -Fixed64.Half);
        var center = Vector2d.Right * Fixed64.Quarter;
        pathing.ResolveSideViewResumeSource("missing", plane, "missing", witness, center,
            Profile, SideViewPolicy, out _, out _).Should().Be(NavigationGuideStatus.NoMap);
        pathing.ResolveSideViewResumeSource("side", plane, "side", witness, center,
            Profile, new NavigationAreaPolicyKey("unpublished", 1), out _, out _).Should().Be(NavigationGuideStatus.Stale);
        var store = pathing.NavigationGraphStore;
        store.MarkSafetyPending();
        try
        {
            pathing.ResolveSideViewResumeSource("side", plane, "side", witness, center,
                Profile, SideViewPolicy, out _, out _).Should().Be(NavigationGuideStatus.CapacityExceeded);
        }
        finally
        {
            store.ClearSafetyPending();
        }

        using var snapshot = TestRequire.NotNull(pathing.TryAcquireNavigationGraph());
        var graph = snapshot.Graph;
        graph.AreaCatalog.TryGet(SideViewPolicy, out var policy).Should().BeTrue();
        var meter = new NavigationWorkMeter(default);
        Resolve(64, 16).Should().Be(NavigationGuideStatus.Success);
        int needed = meter.LookupProbes;
        Resolve(needed - 1, 16).Should().Be(NavigationGuideStatus.BudgetExceeded);
        Resolve(1, 16).Should().Be(NavigationGuideStatus.BudgetExceeded);
        Resolve(0, 16).Should().Be(NavigationGuideStatus.BudgetExceeded);
        Resolve(64, 0).Should().Be(NavigationGuideStatus.BudgetExceeded);
        Resolve(64, 16, "missing").Should().Be(NavigationGuideStatus.Success);

        NavigationGuideStatus Resolve(int lookups, int candidates, string preferred = "side")
        {
            meter.Reset(new NavigationWorkBudget(lookups, candidates, 0, 0, 0, 0, 0, 0, 0, 0, 0));
            return pathing.ImmediateRayWorkspace.RayWork.Workspace.Planar.ResolveSideViewResumeSource(context.World,
                graph, plane, witness, center, Profile, policy!, meter, preferred, out _, out _);
        }
    }
}
