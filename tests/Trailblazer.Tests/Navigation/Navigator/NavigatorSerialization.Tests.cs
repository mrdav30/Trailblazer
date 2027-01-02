using System;
using System.Text.Json;
using Chronicler.Serialization;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Heightmaps;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Trailblazer.Tests.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation;

[Collection("PathingCollection")]
public class NavigatorSerializationTests : IDisposable
{
    public NavigatorSerializationTests()
    {
        TestWorld.Setup();
        TestWorld.World.TryAddGrid(Grid, out _);
    }

    private static GridConfiguration Grid => new(new Vector3d(-8, -8, -8), new Vector3d(16, 16, 16));

    public void Dispose()
    {
        TestWorld.Reset();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void PreparedFramesCannotBeSavedEvenWithoutTurning(bool memoryPack)
    {
        var context = TestWorld.Context;
        foreach (var modules in new[] { NavigatorModules.Motor, NavigatorModules.Steering,
            NavigatorModules.Steering | NavigatorModules.Motor, NavigatorModules.Turning })
        {
            var actor = new TestNavigator();
            try
            {
                actor.Activate(context, new TrekCondition { Medium = TraversalMedium.Solid },
                    default, PathTestFactory.DefaultNavigationProfile, modules: modules);
                context.Simulate();
                actor.AddPositionDelta(Vector3d.Right);
                actor.Simulate();
                var proposed = actor.RequestedFramePosition;
                Assert.Throws<InvalidOperationException>(() => SerializationUtility.SerializeRecord(actor, memoryPack));
                Assert.True(actor.HasPreparedFrame);
                actor.LateSimulate();
                context.LateSimulate();
                Assert.Equal(proposed, actor.Position);
                SerializationUtility.PopulateRecord(actor, SerializationUtility.SerializeRecord(actor, memoryPack), memoryPack);
                Assert.Equal(proposed, actor.Position);
            }
            finally { actor.Reset(); }
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RestoredHoldInputExtendsTheCurrentArcWithoutSpendingTheNextJump(bool memoryPack)
    {
        var context = TestWorld.Context;
        context.SetFrameRate(32);
        var source = CreateNavigator(Vector3d.Zero);
        var target = CreateNavigator(Vector3d.Right);
        try
        {
            source.SetGroundContact(source.FootPosition.Y, Vector3d.Up, updateMotorState: true);
            var motor = source.Motor!;
            motor.Handler.Forces.GravityForce = (Fixed64)8;
            motor.Handler.Jump!.BaseJumpHeight = Fixed64.One;
            motor.Handler.Jump.ExtraJumpHeight = Fixed64.One;
            motor.Handler.Jump.MaxJumpCount = 2;
            context.Simulate();
            source.ApplyInputTrekRequest(isRequestingJump: true);
            source.Simulate();
            source.SetAirborne(surfaceLevel: source.FootPosition.Y);
            source.LateSimulate();
            context.LateSimulate();
            Assert.Equal((Fixed64)4, source.Velocity.Y);

            source.ApplyInputTrekRequest(isHoldingJump: true);
            var payload = SerializationUtility.SerializeRecord(source, memoryPack);
            source.Reset();
            SerializationUtility.PopulateRecord(target, payload, memoryPack);
            Assert.True(target.FrameRequest.IsHoldingJump);
            Assert.False(target.FrameRequest.IsRequestingJump);

            context.Simulate();
            target.Simulate();
            target.LateSimulate();
            context.LateSimulate();
            Assert.Equal((Fixed64)4, target.Velocity.Y);
            Assert.Equal(1, target.Motor!.Handler.Jump!.JumpCount);
            Assert.False(target.FrameRequest.IsHoldingJump);
        }
        finally { source.Reset(); target.Reset(); }
    }

    [Fact]
    public void JsonRoundTrip_ShouldRestoreMotorStateIntoExistingMotor()
    {
        var source = CreateConfiguredMotorAgent();
        NavMotor sourceMotor = TestRequire.NotNull(source.Motor);

        string json = JsonRecordSerializer.Serialize(sourceMotor, writeIndented: true);

        var target = MockMotorAgentTestFactory.CreateMockAgent(startPosition: new Vector3d(-2, 0, -2), startingMedium: TraversalMedium.Solid);
        NavMotor targetMotor = TestRequire.NotNull(target.Motor);
        JsonRecordSerializer.Populate(targetMotor, json);

        AssertMotorStateMatches(sourceMotor, targetMotor);
    }

    [Fact]
    public void JsonWire_ShouldPublishCurrentNavigatorSchemaAndGuidedStateKey()
    {
        var source = CreateNavigator(Vector3d.Zero, size: Fixed64.One);
        ApplyGuidedRequest(source, arrivalRadius: Fixed64.Half);

        string json = JsonRecordSerializer.Serialize(source);

        using JsonDocument document = JsonDocument.Parse(json);
        document.RootElement.GetProperty("SchemaVersion").GetInt32().Should().Be(14);
        document.RootElement.GetProperty("Turning").GetProperty("SchemaVersion").GetInt32().Should().Be(2);
        JsonElement session = document.RootElement.GetProperty("PathSession");
        session.GetProperty("SchemaVersion").GetInt32().Should().Be(2);
        session.TryGetProperty("ArrivalRadius", out _).Should().BeTrue();
        document.RootElement.GetProperty("NavigationProfile").TryGetProperty("ArrivalRadius", out _).Should().BeFalse();
        document.RootElement.GetProperty("IsGuided").GetBoolean().Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RestoreRebuildsAcceptedSpeedFromVelocityWhenTheStartupCacheWasStale(bool useMemoryPack)
    {
        var source = CreateNavigator(Vector3d.Zero);
        source.SetTestMotion(new Vector3d(3, 0, 4));
        Assert.Equal((Fixed64)5, source.Speed);
        var saved = SerializationUtility.SerializeRecord(source, useMemoryPack);
        var stale = SerializationUtility.SetPayloadValue(saved, useMemoryPack, Fixed64.One, "Speed");
        using var replay = CreateReplayContext();
        var target = CreateNavigator(Vector3d.Right, context: replay);
        SerializationUtility.PopulateRecord(target, stale, useMemoryPack);

        Assert.Equal(source.Velocity, target.Velocity);
        Assert.Equal((Fixed64)5, target.Speed);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RestoreRejectsRetiredSchemasInvalidSpeedAndZeroRotationWithoutChangingPose(bool useMemoryPack)
    {
        var source = CreateNavigator(new Vector3d(2, 0, 2));
        using var replay = CreateReplayContext();
        var target = CreateNavigator(new Vector3d(-2, 0, -2), context: replay);
        source.ApplyInputTrekRequest(direction: Vector3d.Right, speed: TrekSpeed.Moderate);
        object current = SerializationUtility.SerializeRecord(source, useMemoryPack);
        object invalid = SerializationUtility.SetPayloadValue(current, useMemoryPack, FixedQuaternion.Zero, "Rotation");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, invalid, useMemoryPack));
        target.Position.Should().Be(new Vector3d(-2, 0, -2));

        foreach (object malformed in new[]
        {
            SerializationUtility.SetPayloadValue(current, useMemoryPack, 10, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(current, useMemoryPack, 11, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(current, useMemoryPack, 12, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(current, useMemoryPack, 13, "SchemaVersion"),
            SerializationUtility.RemovePayloadEntry(current, useMemoryPack, "FrameRequest"),
            SerializationUtility.RemovePayloadEntry(current, useMemoryPack, "FrameRequest", "RequestedSpeed"),
            SerializationUtility.SetPayloadValue(current, useMemoryPack, -4L, "FrameRequest", "RequestedSpeed")
        })
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, malformed, useMemoryPack));
            target.Position.Should().Be(new Vector3d(-2, 0, -2));
        }

        object identity = SerializationUtility.SetPayloadValue(current, useMemoryPack, FixedQuaternion.Identity, "Rotation");
        SerializationUtility.PopulateRecord(source, identity, useMemoryPack);
        SerializationUtility.PopulateRecord(target, identity, useMemoryPack);
        target.Rotation.Should().Be(FixedQuaternion.Identity);
        target.Forward.Should().Be(Vector3d.Forward);
        target.FrameRequest.Speed.Should().Be(TrekSpeed.Moderate);

        FixedQuaternion delta = FixedQuaternion.FromAxisAngle(Vector3d.Up, Fixed64.HalfPi);
        source.ApplyRotationDelta(delta);
        target.ApplyRotationDelta(delta);
        source.LateSimulate();
        target.LateSimulate();
        target.Rotation.Should().Be(source.Rotation);
        target.Forward.Should().Be(source.Forward);
        target.Position.Should().Be(source.Position);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RestoredZeroFacingCannotPromoteTravelOverAnExplicitTurn(bool useMemoryPack)
    {
        var source = CreateNavigator(Vector3d.Zero);
        var target = CreateNavigator(Vector3d.Right);
        try
        {
            source.FaceMovement = false;
            source.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast, Vector3d.Backward);
            source.Turning!.RequestTurnDirection(source.Forward, Vector3d.Left, Fixed64.One);
            var payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
            payload = SerializationUtility.SetPayloadValue<Vector3d?>(
                payload, useMemoryPack, Vector3d.Zero, "FrameRequest", "FacingDirection");

            source.Reset();
            SerializationUtility.PopulateRecord(target, payload, useMemoryPack);
            TestWorld.Context.Simulate();
            target.Simulate();
            target.LateSimulate();
            TestWorld.Context.LateSimulate();

            target.Rotation.Should().Be(FixedQuaternion.FromDirection(Vector3d.Left));
        }
        finally
        {
            source.Reset();
            target.Reset();
        }
    }

    [Theory]
    [InlineData("TargetRotation")]
    [InlineData("PendingTarget")]
    public void Restore_ShouldRejectZeroTurningRotationsBeforeChangingPose(string field)
    {
        var source = CreateNavigator(Vector3d.Right);
        var target = CreateNavigator(Vector3d.Left);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack: false);
        object invalid = SerializationUtility.SetPayloadValue(payload, false, FixedQuaternion.Zero, "Turning", field);

        source.Reset();
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, invalid, false));
        target.Position.Should().Be(Vector3d.Left);
    }

    [Theory]
    [InlineData(false, "SchemaVersion")]
    [InlineData(false, "TurningSchema")]
    [InlineData(false, "RetiredTurningSchema")]
    [InlineData(false, "TurnMode")]
    [InlineData(false, "JumpSchema")]
    [InlineData(false, "JumpStartTime")]
    [InlineData(false, "IsInitialized")]
    [InlineData(false, "Water")]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, "SchemaVersion")]
    [InlineData(true, "TurningSchema")]
    [InlineData(true, "RetiredTurningSchema")]
    [InlineData(true, "TurnMode")]
    [InlineData(true, "JumpSchema")]
    [InlineData(true, "JumpStartTime")]
    [InlineData(true, "IsInitialized")]
    [InlineData(true, "Water")]
#endif
    public void InvalidRecordsRejectWithoutDiscardingPreparedShellMotion(bool useMemoryPack, string defect)
    {
        var source = CreateNavigator(new Vector3d(4, 0, 4));
        source.FaceMovement = false;
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        payload = defect switch
        {
            "SchemaVersion" => SerializationUtility.SetPayloadValue(payload, useMemoryPack, 8, "SchemaVersion"),
            "TurningSchema" => SerializationUtility.RemovePayloadEntry(payload, useMemoryPack, "Turning", "SchemaVersion"),
            "RetiredTurningSchema" => SerializationUtility.SetPayloadValue(payload, useMemoryPack, 1, "Turning", "SchemaVersion"),
            "TurnMode" => SerializationUtility.RemovePayloadEntry(payload, useMemoryPack, "Turning", "TurnMode"),
            "IsInitialized" => SerializationUtility.RemovePayloadEntry(payload, useMemoryPack, "Motor", defect),
            "Water" => SerializationUtility.RemovePayloadEntry(payload, useMemoryPack, "Motor", "Handler", defect),
            _ => SerializationUtility.RemovePayloadEntry(payload, useMemoryPack, "Motor", "Handler", "Jump",
                defect == "JumpSchema" ? "SchemaVersion" : defect)
        };
        source.Reset();
        var target = CreateNavigator(new Vector3d(-3, 0, -3));
        try
        {
            target.Simulate();
            target.AddPositionDelta(Vector3d.Right);
            Vector3d before = target.Position;
            Vector3d requested = target.RequestedFramePosition;
            NavMotor motor = target.Motor!;
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, payload, useMemoryPack));
            Assert.Equal(before, target.Position);
            Assert.True(target.FaceMovement);
            Assert.Same(motor, target.Motor);
            Assert.True(motor.TraversalInProgress);
            target.LateSimulate();
            Assert.Equal(requested, target.Position);
            Assert.False(motor.TraversalInProgress);
        }
        finally { source.Reset(); target.Reset(); }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldRestoreGroundSurfaceNormalIndependentlyFromPlatformTransform(
        bool useMemoryPack)
    {
        var source = CreateNavigator(Vector3d.Zero);
        var surfaceNormal = new Vector3d(
            Fixed64.Zero,
            Fixed64.FromFraction(4, 5),
            Fixed64.FromFraction(3, 5));
        source.SetGroundContact(
            surfaceLevel: Fixed64.Zero,
            surfaceNormal: surfaceNormal,
            platform: new PlatformSnapshot(7, Fixed4x4.Identity),
            updateMotorState: true);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        var target = CreateNavigator(new Vector3d(-3, 0, -3), profile: source.NavigationProfile);

        source.Reset();
        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        target.FrameCondition.GroundState.Should().NotBeNull();
        GroundCondition ground = target.FrameCondition.GroundState.Value;
        ground.SurfaceNormal.Should().Be(surfaceNormal);
        ground.Platform.Transform.Up.Should().Be(Vector3d.Up);
        TestRequire.NotNull(target.Motor).CurrentState.SurfaceNormal.Should().Be(surfaceNormal);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldPreserveScheduledPolicyAndRejectOldOrInvalidPolicyTransactionally(bool useMemoryPack)
    {
        var source = CreateNavigator(Vector3d.Zero);
        source.Steering!.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        var target = CreateNavigator(Vector3d.Zero, profile: source.NavigationProfile);
        source.Reset();
        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);
        target.Steering!.AcquisitionMode.Should().Be(NavigationAcquisitionMode.Scheduled);
        target.Steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Immediate);
        object old = SerializationUtility.SetPayloadValue(payload, useMemoryPack, 6, "SchemaVersion");
        Action oldLoad = () => SerializationUtility.PopulateRecord(target, old, useMemoryPack);
        oldLoad.Should().Throw<InvalidOperationException>();
        object invalid = SerializationUtility.SetPayloadValue(payload, useMemoryPack, 99, "Steering", "AcquisitionMode");
        Action invalidLoad = () => SerializationUtility.PopulateRecord(target, invalid, useMemoryPack);
        invalidLoad.Should().Throw<ArgumentOutOfRangeException>();
        target.Steering.AcquisitionMode.Should().Be(NavigationAcquisitionMode.Immediate);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldRejectMismatchedNavigationProfileWithoutMutatingShell(bool useMemoryPack)
    {
        var source = CreateNavigator(new Vector3d(4, 0, 4), size: (Fixed64)2);
        var target = CreateNavigator(new Vector3d(-3, 0, -3), size: Fixed64.One);
        NavigationAgentProfile shellProfile = target.NavigationProfile;
        Vector3d shellPosition = target.Position;
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);

        source.Reset();
        Action populate = () => SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        populate.Should().Throw<InvalidOperationException>();
        target.NavigationProfile.Should().Be(shellProfile);
        target.Position.Should().Be(shellPosition);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(false, 4)]
    [InlineData(false, 5)]
    [InlineData(false, 6)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    [InlineData(true, 4)]
    [InlineData(true, 5)]
    [InlineData(true, 6)]
#endif
    public void RoundTrip_ShouldRejectMissingOrInvalidFinalSchemaTransactionally(
        bool useMemoryPack,
        int invalidKind)
    {
        var source = CreateNavigator(Vector3d.Zero, size: Fixed64.One);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        payload = invalidKind switch
        {
            0 => SerializationUtility.RemovePayloadEntry(payload, useMemoryPack, "SchemaVersion"),
            1 => SerializationUtility.SetPayloadValue(payload, useMemoryPack, 99, "SchemaVersion"),
            2 => SerializationUtility.RemovePayloadEntry(
                payload,
                useMemoryPack,
                "PathSession",
                "SchemaVersion"),
            3 => SerializationUtility.SetPayloadValue(
                payload,
                useMemoryPack,
                99,
                "FrameCondition",
                "Medium"),
            4 => SerializationUtility.SetPayloadValue(payload, useMemoryPack, 4, "SchemaVersion"),
            5 => SerializationUtility.SetPayloadValue(
                payload,
                useMemoryPack,
                -Fixed64.One,
                "NavigationProfile",
                "Radius"),
            6 => SerializationUtility.SetPayloadValue(payload, useMemoryPack, 5, "SchemaVersion"),
            _ => throw new InvalidOperationException()
        };

        var target = CreateNavigator(new Vector3d(-3, 0, -3), profile: source.NavigationProfile);
        PathQuery shellQuery = new(
            new NavigationEndpoint(target.FootPosition),
            new NavigationEndpoint(new Vector3d(2, 0, 0)),
            target.NavigationProfile,
            new NavigationAreaPolicyKey("serialization-shell", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
            PathAlgorithm.AStar,
            new NavigationWorkBudget(8, 8, 8, 8, 8, 1, 1, 1, 1, 1, 1),
            allowTransitions: true);
        target.ApplyGuidedTrekRequest(shellQuery);
        Vector3d shellPosition = target.Position;

        source.Reset();
        Action populate = () => SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        populate.Should().Throw<InvalidOperationException>();
        target.Position.Should().Be(shellPosition);
        TestRequire.NotNull(target.Steering).CurrentQuery.Should().Be(shellQuery);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldRejectNegativePathBudgetWithoutChangingShellIntent(
        bool useMemoryPack)
    {
        var source = CreateNavigator(Vector3d.Zero);
        ApplyGuidedRequest(source);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        payload = SerializationUtility.SetPayloadValue(
            payload,
            useMemoryPack,
            -1,
            "PathSession",
            "MaxLookupProbes");
        var target = CreateNavigator(new Vector3d(-3, 0, -3), profile: source.NavigationProfile);
        ApplyGuidedRequest(target);
        PathQuery shellQuery = TestRequire.NotNull(target.Steering).CurrentQuery!.Value;
        Vector3d shellPosition = target.Position;

        source.Reset();
        Action populate = () => SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        populate.Should().Throw<InvalidOperationException>();
        target.Position.Should().Be(shellPosition);
        TestRequire.NotNull(target.Steering).CurrentQuery.Should().Be(shellQuery);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldPreserveRequestRadiusAndRejectRetiredArrivalRecords(bool useMemoryPack)
    {
        var source = CreateNavigator(Vector3d.Zero);
        var target = CreateNavigator(new Vector3d(-3, 0, -3), profile: source.NavigationProfile);
        try
        {
            ApplyGuidedRequest(source, arrivalRadius: Fixed64.Half);
            ApplyGuidedRequest(target);
            var steering = TestRequire.NotNull(target.Steering);
            PathQuery shellQuery = steering.CurrentQuery!.Value;
            Vector3d shellPosition = target.Position;
            object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
            source.Reset();
            object[] invalidRecords =
            [
                SerializationUtility.SetPayloadValue(payload, useMemoryPack, 9, "SchemaVersion"),
                SerializationUtility.SetPayloadValue(payload, useMemoryPack, false, "IsGuided"),
                SerializationUtility.SetPayloadValue(payload, useMemoryPack, true, "Steering", "IsAtDestination"),
                SerializationUtility.SetPayloadValue(payload, useMemoryPack, (byte)1, "Steering", "ResumeLeg"),
                SerializationUtility.SetPayloadValue(payload, useMemoryPack, 1, "PathSession", "SchemaVersion"),
                SerializationUtility.SetPayloadValue(payload, useMemoryPack, -Fixed64.One, "PathSession", "ArrivalRadius")
            ];
            foreach (object invalid in invalidRecords)
            {
                Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, invalid, useMemoryPack));
                target.Position.Should().Be(shellPosition);
                steering.CurrentQuery.Should().Be(shellQuery);
            }

            // A saved direct hint cannot authorize an unresolved goal-region route.
            object directHint = SerializationUtility.SetPayloadValue(payload, useMemoryPack, true, "Steering", "HasLineOfSightPath");
            SerializationUtility.PopulateRecord(target, directHint, useMemoryPack);
            steering.CurrentQuery!.Value.ArrivalRadius.Should().Be(Fixed64.Half);
            steering.HasLineOfSightPath.Should().BeFalse();
        }
        finally { source.Reset(); target.Reset(); }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, true)]
    [InlineData(true, false)]
#endif
    public void Populate_ShouldPreserveBufferedShellTurnWhenSchema7OrLateMotorValidationFails(
        bool useMemoryPack,
        bool retiredSchema)
    {
        var source = CreateNavigator(new Vector3d(4, 0, 4));
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        payload = retiredSchema
            ? SerializationUtility.SetPayloadValue(payload, useMemoryPack, 7, "SchemaVersion")
            : SerializationUtility.SetPayloadValue(payload, useMemoryPack, -Fixed64.One,
                "Motor", "Handler", "Move", "MaxFastSpeed");
        var target = CreateNavigator(new Vector3d(-3, 0, -3), profile: source.NavigationProfile);
        NavTurning turning = TestRequire.NotNull(target.Turning);
        turning.RequestTurnDirection(target.Forward, Vector3d.Left, interpolation: Fixed64.One);
        Vector3d shellPosition = target.Position;
        FixedQuaternion shellRotation = target.Rotation;

        target.Simulate();
        Assert.True(turning.IsTurnPrepared);
        source.Reset();
        Action populate = () => SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        populate.Should().Throw<InvalidOperationException>();
        target.Position.Should().Be(shellPosition);
        target.Rotation.Should().Be(shellRotation);
        target.Turning.Should().BeSameAs(turning);
        Assert.True(turning.IsTurnPrepared);
        target.LateSimulate();
        target.Rotation.Should().Be(FixedQuaternion.FromDirection(Vector3d.Left));
        turning.TargetReached.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
#endif
    public void RoundTrip_ShouldRejectEachInvalidPathSessionDiscriminatorTransactionally(
        bool useMemoryPack,
        int invalidKind)
    {
        var source = CreateNavigator(Vector3d.Zero);
        ApplyGuidedRequest(source);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        payload = invalidKind switch
        {
            0 => SerializationUtility.SetPayloadValue(payload, useMemoryPack, 99, "PathSession", "Algorithm"),
            1 => SerializationUtility.SetPayloadValue(payload, useMemoryPack, 0, "PathSession", "TargetMedia"),
            2 => SerializationUtility.SetPayloadValue(payload, useMemoryPack, 8, "PathSession", "TargetMedia"),
            3 => SerializationUtility.SetPayloadValue(payload, useMemoryPack, " ", "PathSession", "AreaPolicyId"),
            _ => throw new InvalidOperationException()
        };
        var target = CreateNavigator(new Vector3d(-3, 0, -3), profile: source.NavigationProfile);
        PathQuery shellQuery = new(
            new NavigationEndpoint(target.FootPosition),
            new NavigationEndpoint(new Vector3d(2, 0, 0)),
            target.NavigationProfile,
            new NavigationAreaPolicyKey("serialization-shell", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
            PathAlgorithm.AStar,
            new NavigationWorkBudget(8, 8, 8, 8, 8, 1, 1, 1, 1, 1, 1),
            allowTransitions: true);
        target.ApplyGuidedTrekRequest(shellQuery);

        source.Reset();
        Action populate = () => SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        populate.Should().Throw<InvalidOperationException>();
        TestRequire.NotNull(target.Steering).CurrentQuery.Should().Be(shellQuery);
    }

    [Theory]
    [InlineData("Steering", "BrakingPower")]
    [InlineData("Steering", "WaypointTolerance")]
    [InlineData("Turning", "TurnRate")]
    [InlineData("Motor", "MaxSlowSpeed")]
    [InlineData("Motor", "MaxModerateSpeed")]
    [InlineData("Motor", "MaxSidewaysSpeed")]
    [InlineData("Motor", "MaxBackwardsSpeed")]
    [InlineData("Motor", "MaxGroundAcceleration")]
    [InlineData("Motor", "MaxAirAcceleration")]
    public void JsonPopulate_ShouldRejectNegativeNestedControllerLimitsTransactionally(
        string component,
        string member)
    {
        var source = CreateNavigator(new Vector3d(4, 0, 4));
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack: false);
        string[] path = component == "Motor"
            ? new[] { "Motor", "Handler", "Move", member }
            : new[] { component, member };
        payload = SerializationUtility.SetPayloadValue(
            payload,
            useMemoryPack: false,
            -Fixed64.One,
            path);
        var target = CreateNavigator(
            new Vector3d(-3, 0, -3),
            profile: source.NavigationProfile);
        Vector3d shellPosition = target.Position;
        NavSteering shellSteering = TestRequire.NotNull(target.Steering);
        NavTurning shellTurning = TestRequire.NotNull(target.Turning);
        NavMotor shellMotor = TestRequire.NotNull(target.Motor);
        Fixed64 brakingPower = shellSteering.BrakingPower;
        Fixed64 waypointTolerance = shellSteering.WaypointTolerance;
        Fixed64 groupFactor = shellSteering.GroupFactor;
        Fixed64 avoidFactor = shellSteering.AvoidFactor;
        TurnSettings turnSettings = shellTurning.Settings;
        MoveLocomotion move = shellMotor.Handler.Move;
        TrekSpeeds speeds = move.Speeds;
        Fixed64 maxSidewaysSpeed = move.MaxSidewaysSpeed;
        Fixed64 maxBackwardsSpeed = move.MaxBackwardsSpeed;
        Fixed64 maxGroundAcceleration = move.MaxGroundAcceleration;
        Fixed64 maxAirAcceleration = move.MaxAirAcceleration;

        source.Reset();
        Action populate = () => SerializationUtility.PopulateRecord(
            target,
            payload,
            useMemoryPack: false);

        populate.Should().Throw<InvalidOperationException>();
        target.Position.Should().Be(shellPosition);
        shellSteering.BrakingPower.Should().Be(brakingPower);
        shellSteering.WaypointTolerance.Should().Be(waypointTolerance);
        shellSteering.GroupFactor.Should().Be(groupFactor);
        shellSteering.AvoidFactor.Should().Be(avoidFactor);
        shellTurning.Settings.Should().Be(turnSettings);
        move.Speeds.Should().Be(speeds);
        move.MaxSidewaysSpeed.Should().Be(maxSidewaysSpeed);
        move.MaxBackwardsSpeed.Should().Be(maxBackwardsSpeed);
        move.MaxGroundAcceleration.Should().Be(maxGroundAcceleration);
        move.MaxAirAcceleration.Should().Be(maxAirAcceleration);
    }

    [Theory]
    [InlineData(false, "GroupFactor")]
    [InlineData(false, "AvoidFactor")]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, "GroupFactor")]
    [InlineData(true, "AvoidFactor")]
#endif
    public void Populate_ShouldRejectNegativeSteeringFactorsTransactionally(
        bool useMemoryPack,
        string member)
    {
        var source = CreateNavigator(new Vector3d(4, 0, 4));
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        payload = SerializationUtility.SetPayloadValue(
            payload, useMemoryPack, Fixed64.FromRaw(-1), "Steering", member);
        var target = CreateNavigator(new Vector3d(-3, 0, -3), profile: source.NavigationProfile);
        NavSteering steering = TestRequire.NotNull(target.Steering);
        steering.GroupFactor = (Fixed64)2;
        steering.AvoidFactor = (Fixed64)4;
        ApplyGuidedRequest(target);
        PathQuery? query = steering.CurrentQuery;

        source.Reset();
        Action populate = () => SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        populate.Should().Throw<InvalidOperationException>();
        target.Position.Should().Be(new Vector3d(-3, 0, -3));
        target.Steering.Should().BeSameAs(steering);
        steering.GroupFactor.Should().Be((Fixed64)2);
        steering.AvoidFactor.Should().Be((Fixed64)4);
        steering.CurrentQuery.Should().Be(query);
        steering.ShouldMove.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, 0L, 4L << 32)]
    [InlineData(false, 2L << 32, 0L)]
    [InlineData(false, long.MaxValue, long.MaxValue)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, 0L, 4L << 32)]
    [InlineData(true, 2L << 32, 0L)]
    [InlineData(true, long.MaxValue, long.MaxValue)]
#endif
    public void RoundTrip_ShouldPreserveValidSteeringFactors(
        bool useMemoryPack,
        long rawGroupFactor,
        long rawAvoidFactor)
    {
        var source = CreateNavigator(Vector3d.Zero);
        NavSteering sourceSteering = TestRequire.NotNull(source.Steering);
        sourceSteering.GroupFactor = Fixed64.FromRaw(rawGroupFactor);
        sourceSteering.AvoidFactor = Fixed64.FromRaw(rawAvoidFactor);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        var target = CreateNavigator(new Vector3d(-3, 0, -3), profile: source.NavigationProfile);

        source.Reset();
        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        NavSteering restored = TestRequire.NotNull(target.Steering);
        restored.GroupFactor.Should().Be(Fixed64.FromRaw(rawGroupFactor));
        restored.AvoidFactor.Should().Be(Fixed64.FromRaw(rawAvoidFactor));
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void Populate_ShouldRestoreCanonicalDefaultsForOmittedSteeringFactors(bool useMemoryPack)
    {
        var source = CreateNavigator(Vector3d.Zero);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        payload = SerializationUtility.RemovePayloadEntry(payload, useMemoryPack, "Steering", "GroupFactor");
        payload = SerializationUtility.RemovePayloadEntry(payload, useMemoryPack, "Steering", "AvoidFactor");
        var target = CreateNavigator(new Vector3d(-3, 0, -3), profile: source.NavigationProfile);
        NavSteering steering = TestRequire.NotNull(target.Steering);
        steering.GroupFactor = Fixed64.Zero;
        steering.AvoidFactor = Fixed64.Zero;

        source.Reset();
        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        steering.GroupFactor.Should().Be((Fixed64)10);
        steering.AvoidFactor.Should().Be((Fixed64)3);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldReadCurrentGuidedStateWireKey(bool useMemoryPack)
    {
        var source = CreateNavigator(Vector3d.Zero, size: Fixed64.One);
        ApplyGuidedRequest(source);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        var target = CreateNavigator(new Vector3d(-3, 0, -3), profile: source.NavigationProfile);
        target.IsGuided.Should().BeFalse();

        source.Reset();
        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        target.IsGuided.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void DuplicateIdentityLeavesTheLiveGuideAndBothReservationsIntact(bool useMemoryPack)
    {
        var world = TestWorld.Context;
        Assert.True(Grid.TryNormalize(out var binding));
        var start = new VoxelIndex(8, 8, 8);
        var end = new VoxelIndex(9, 8, 9);
        var floor = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        var map = new NavigationMapBuilder("bend", binding)
            .AddCell(start, floor).AddCell(new VoxelIndex(9, 8, 8), floor).AddCell(end, floor).Build();
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        GuidedPathTestScene.PublishMapAndPolicy(world, map, 1, OverlayReplacementPolicy.Clear, 1, policy, 2);
        world.LateSimulate();

        var foot = GuidedPathTestScene.Anchor(binding, start);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Quarter),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        var target = CreateNavigator(foot + Vector3d.Up * profile.Shape.RootToFootOffsetY, profile: profile);
        var query = new PathQuery(new NavigationEndpoint(foot, "bend"),
            new NavigationEndpoint(GuidedPathTestScene.Anchor(binding, end), "bend"), profile, policy.Key,
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), PathAlgorithm.FlowField,
            new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 0, 1024, 0), allowTransitions: false);
        var source = CreateNavigator(Vector3d.Left, profile: profile);
        var record = SerializationUtility.SerializeRecord(source, useMemoryPack);
        var originalId = target.GlobalId;
        var recordedId = source.GlobalId;
        target.ApplyGuidedTrekRequest(query, TrekSpeed.Stationary);
        world.Simulate();
        target.Simulate();
        var steering = TestRequire.NotNull(target.Steering);
        Assert.True(steering.HasNavigationGuidance);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, record, useMemoryPack));
        Assert.Equal(originalId, target.GlobalId);
        Assert.True(target.HasPreparedFrame);
        Assert.True(steering.HasNavigationGuidance);
        Assert.Equal(query, steering.CurrentQuery);
        target.LateSimulate();
        world.LateSimulate();

        var probe = new TestNavigator(world);
        void Reserve(Guid id) => probe.Setup(foot, profile, globalId: id);
        Assert.Throws<InvalidOperationException>(() => Reserve(originalId));
        Assert.Throws<InvalidOperationException>(() => Reserve(recordedId));
        source.Reset();
        SerializationUtility.PopulateRecord(target, record, useMemoryPack);
        Assert.Equal(recordedId, target.GlobalId);
        Assert.Throws<InvalidOperationException>(() => Reserve(recordedId));
        Reserve(originalId);
        probe.Reset();
        target.Reset();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, false)]
    [InlineData(true, true)]
#endif
    public void Populate_ShouldChangeOccupancyTransactionally(
        bool useMemoryPack,
        bool malformed)
    {
        Vector3d loadedPosition = new(4, 0, 4);
        Vector3d shellPosition = new(-4, 0, -4);
        var source = CreateNavigator(loadedPosition);
        Guid loadedId = source.GlobalId;
        NavigationAgentProfile profile = source.NavigationProfile;
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        if (malformed)
        {
            payload = SerializationUtility.SetPayloadValue(
                payload,
                useMemoryPack,
                -Fixed64.One,
                "Motor",
                "Handler",
                "Move",
                "MaxFastSpeed");
        }
        source.Reset();

        var target = CreateNavigator(shellPosition, profile: profile);
        Guid shellId = target.GlobalId;
        (_, Voxel oldVoxel) = TestRequire.GridAndVoxelAt(TestWorld.Context, shellPosition);
        (_, Voxel loadedVoxel) = TestRequire.GridAndVoxelAt(TestWorld.Context, loadedPosition);
        shellId.Should().NotBe(loadedId);
        oldVoxel.OccupantCount.Should().Be(1);
        loadedVoxel.OccupantCount.Should().Be(0);

        Action populate = () => SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        if (malformed)
        {
            populate.Should().Throw<InvalidOperationException>();
            target.GlobalId.Should().Be(shellId);
            target.Position.Should().Be(shellPosition);
            oldVoxel.OccupantCount.Should().Be(1);
            loadedVoxel.OccupantCount.Should().Be(0);
            GridOccupantManager.GetOccupiedIndices(TestWorld.World, target)
                .Should().Equal(oldVoxel.WorldIndex);
            return;
        }

        populate.Should().NotThrow();
        target.GlobalId.Should().Be(loadedId);
        target.Position.Should().Be(loadedPosition);
        oldVoxel.OccupantCount.Should().Be(0);
        loadedVoxel.OccupantCount.Should().Be(1);
        GridOccupantManager.GetOccupiedIndices(TestWorld.World, target)
            .Should().Equal(loadedVoxel.WorldIndex);
    }

#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [Fact]
    public void MemoryPackRoundTrip_ShouldRestoreMotorStateIntoExistingMotor()
    {
        var source = CreateConfiguredMotorAgent();
        NavMotor sourceMotor = TestRequire.NotNull(source.Motor);

        byte[] data = MemoryPackRecordSerializer.Serialize(sourceMotor);

        var target = MockMotorAgentTestFactory.CreateMockAgent(startPosition: new Vector3d(-2, 0, -2), startingMedium: TraversalMedium.Solid);
        NavMotor targetMotor = TestRequire.NotNull(target.Motor);
        MemoryPackRecordSerializer.Populate(targetMotor, data);

        AssertMotorStateMatches(sourceMotor, targetMotor);
    }

#endif

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldContinueActiveTurningAfterNavigatorLoad(bool useMemoryPack)
    {
        var source = CreateNavigator(new Vector3d(2, 0, 2));
        source.FaceMovement = false;
        NavTurning sourceTurning = TestRequire.NotNull(source.Turning);
        sourceTurning.Settings = TurnSettings.AngularSpeed(Fixed64.FromFraction(7, 20));
        sourceTurning.RequestTurnDirection(source.Forward, Vector3d.Right, interpolation: Fixed64.Half);
        source.Simulate();
        source.LateSimulate();

        sourceTurning.TargetReached.Should().BeFalse();
        sourceTurning.TargetRotation.Should().NotBe(FixedQuaternion.Identity);
        sourceTurning.RequestTurnDirection(source.Forward, Vector3d.Left, interpolation: Fixed64.One);

        using var replay = CreateReplayContext();
        var target = CreateNavigator(new Vector3d(-4, 0, -4), profile: source.NavigationProfile, context: replay);
        SerializationUtility.PopulateRecord(target, SerializationUtility.SerializeRecord(source, useMemoryPack), useMemoryPack);
        NavTurning targetTurning = TestRequire.NotNull(target.Turning);

        target.FaceMovement.Should().BeFalse();
        AssertTurningStateMatches(sourceTurning, targetTurning);
        target.Rotation.Should().Be(source.Rotation);
        FixedQuaternion restoredRotation = target.Rotation;
        for (int frame = 0; frame < 6; frame++)
        {
            source.Simulate();
            source.LateSimulate();
            target.Simulate();
            target.LateSimulate();

            target.Rotation.Should().Be(source.Rotation, "turn continuation must replay exactly at frame {0}", frame);
            target.Forward.Should().Be(source.Forward);
            AssertTurningStateMatches(sourceTurning, targetTurning);
        }
        targetTurning.TargetReached.Should().BeFalse("the buffered turn must not accelerate the active turn");
        targetTurning.HasPendingTurn.Should().BeTrue();
        target.Rotation.Should().NotBe(restoredRotation, "restoring an active turn must not leave it idle");
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldRestoreNavigatorHeightmapGroundingSettings(bool useMemoryPack)
    {
        var source = CreateNavigator(new Vector3d(2, 0, 2));
        source.ConfigureHeightmapGrounding(
            HeightmapGroundingMode.SurfaceLevelAndPosition,
            layerName: "Ground",
            groundOffset: Fixed64.Half,
            snapTolerance: (Fixed64)2);
        source.HeightmapGrounding.ActiveLayerName = "Platform";

        var target = CreateNavigator(new Vector3d(-4, 0, -4), profile: source.NavigationProfile);

        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        source.Reset();
        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        target.HeightmapGrounding.Mode.Should().Be(HeightmapGroundingMode.SurfaceLevelAndPosition);
        target.HeightmapGrounding.LayerName.Should().Be("Ground");
        target.HeightmapGrounding.ActiveLayerName.Should().Be("Platform");
        target.HeightmapGrounding.GroundOffset.Should().Be(Fixed64.Half);
        target.HeightmapGrounding.SnapTolerance.Should().Be((Fixed64)2);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldRejectNegativeHeightmapSnapToleranceWithoutChangingShell(
        bool useMemoryPack)
    {
        var source = CreateNavigator(new Vector3d(2, 0, 2));
        source.ConfigureHeightmapGrounding(
            HeightmapGroundingMode.SurfaceLevelAndPosition,
            layerName: "Source",
            snapTolerance: Fixed64.One);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        payload = SerializationUtility.SetPayloadValue(
            payload,
            useMemoryPack,
            -Fixed64.One,
            "HeightmapGrounding",
            "SnapTolerance");
        var target = CreateNavigator(new Vector3d(-4, 0, -4), profile: source.NavigationProfile);
        target.ConfigureHeightmapGrounding(
            HeightmapGroundingMode.SurfaceLevelOnly,
            layerName: "Shell",
            snapTolerance: Fixed64.Half);
        Vector3d shellPosition = target.Position;

        source.Reset();
        Action populate = () => SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        populate.Should().Throw<ArgumentOutOfRangeException>();
        target.Position.Should().Be(shellPosition);
        target.HeightmapGrounding.Mode.Should().Be(HeightmapGroundingMode.SurfaceLevelOnly);
        target.HeightmapGrounding.LayerName.Should().Be("Shell");
        target.HeightmapGrounding.SnapTolerance.Should().Be(Fixed64.Half);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldRestoreHeightmapGroundingSettingsWithoutCreatingHeightmapData(bool useMemoryPack)
    {
        RegisterHeightmapSurface("MissingAfterLoad", height: 4, minSelectionY: Fixed64.Zero, maxSelectionY: (Fixed64)8);
        Fixed64 footOffset = PathTestFactory.DefaultNavigationProfile.Shape.RootToFootOffsetY;
        var source = CreateNavigator(new Vector3d(Fixed64.Zero, (Fixed64)4 + footOffset, Fixed64.Zero));
        source.ConfigureHeightmapGrounding(HeightmapGroundingMode.SurfaceLevelAndPosition);
        source.ApplyHeightmapGrounding().Should().BeTrue();
        source.HeightmapGrounding.ActiveLayerName.Should().Be("MissingAfterLoad");

        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        var profile = source.NavigationProfile;
        source.Reset();
        TestWorld.Context.Reset();

        var target = CreateNavigator(
            new Vector3d(Fixed64.Zero, (Fixed64)4 + footOffset, Fixed64.Zero),
            profile: profile);
        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        target.HeightmapGrounding.Mode.Should().Be(HeightmapGroundingMode.SurfaceLevelAndPosition);
        target.HeightmapGrounding.ActiveLayerName.Should().Be("MissingAfterLoad");
        target.ApplyHeightmapGrounding().Should().BeFalse();
        TestWorld.Context.Heightmaps.IsRegistered("MissingAfterLoad").Should().BeFalse();
    }

#if !TRAILBLAZER_DISABLE_MEMORYPACK
#endif

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldSupportPartialNavigatorPayloads_AndPreserveOmittedBranches(bool useMemoryPack)
    {
        var source = CreateConfiguredNavigator();
        source.OccupantGroupId = 9;
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);

        payload = SerializationUtility.RemovePayloadEntry(payload, useMemoryPack, "OccupantGroupId");
        payload = SerializationUtility.RemovePayloadEntry(payload, useMemoryPack, "Steering");
        payload = SerializationUtility.RemovePayloadEntry(payload, useMemoryPack, "Turning");
        payload = SerializationUtility.RemovePayloadEntry(payload, useMemoryPack, "Motor");

        var target = CreateNavigator(new Vector3d(-4, 0, -4), profile: source.NavigationProfile);
        target.OccupantGroupId = 9;
        NavSteering targetSteering = TestRequire.NotNull(target.Steering);
        NavTurning targetTurning = TestRequire.NotNull(target.Turning);
        NavMotor targetMotor = TestRequire.NotNull(target.Motor);
        targetSteering.WaypointTolerance = (Fixed64)0.33f;
        targetTurning.Settings = TurnSettings.AngularSpeed(Fixed64.FromFraction(72, 100));
        targetMotor.Handler.Move.Speeds = new TrekSpeeds((Fixed64)2, (Fixed64)5, (Fixed64)8);

        var position = source.Position;
        source.Reset();
        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        target.Position.Should().Be(position);
        // since we removed the occupantGroupId entry, it should fall back to the default value of 1
        // regardless of the source and target values before population
        target.OccupantGroupId.Should().Be(1);
        targetSteering.WaypointTolerance.Should().Be((Fixed64)0.33f);
        targetTurning.Settings.Should().Be(TurnSettings.AngularSpeed(Fixed64.FromFraction(72, 100)));
        targetMotor.Handler.Move.Speeds.Should().Be(new TrekSpeeds((Fixed64)2, (Fixed64)5, (Fixed64)8));
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldPopulateDerivedNavigatorShellWithoutOptionalControllers(bool useMemoryPack)
    {
        var source = CreateNavigator(new Vector3d(3, 1, 2));
        source.ConfigurePartialControllerShell(
            includeSteering: false,
            includeTurning: false,
            includeMotor: false);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        var target = CreateNavigator(new Vector3d(-3, 0, -2), profile: source.NavigationProfile);
        target.ConfigurePartialControllerShell(
            includeSteering: false,
            includeTurning: false,
            includeMotor: false);

        var expected = (source.Position, source.LastPosition, source.NavigationProfile);
        source.Reset();
        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        target.Position.Should().Be(expected.Position);
        target.LastPosition.Should().Be(expected.LastPosition);
        target.NavigationProfile.Should().Be(expected.NavigationProfile);
        target.Steering.Should().BeNull();
        target.Turning.Should().BeNull();
        target.Motor.Should().BeNull();
        target.IsActive.Should().BeFalse();
        target.Invoking(navigator => navigator.Reset()).Should().NotThrow();
    }

    [Fact]
    public void JsonPopulate_ShouldRestoreDefaultHeightmapGroundingWhenNestedSettingsAreNull()
    {
        var source = CreateNavigator(new Vector3d(2, 0, 2));
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack: false);
        payload = SerializationUtility.SetPayloadValue<object?>(
            payload,
            useMemoryPack: false,
            value: null,
            "HeightmapGrounding");
        var target = CreateNavigator(new Vector3d(-2, 0, -2), profile: source.NavigationProfile);
        target.ConfigureHeightmapGrounding(
            HeightmapGroundingMode.SurfaceLevelAndPosition,
            layerName: "BeforeLoad",
            groundOffset: Fixed64.One,
            snapTolerance: Fixed64.One);

        source.Reset();
        SerializationUtility.PopulateRecord(target, payload, useMemoryPack: false);

        target.HeightmapGrounding.Mode.Should().Be(HeightmapGroundingMode.Disabled);
        target.HeightmapGrounding.ActiveLayerName.Should().BeNull();
        target.HeightmapGrounding.GroundOffset.Should().Be(Fixed64.Zero);
        target.HeightmapGrounding.SnapTolerance.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldUseBackwardCompatibleDefaults_WhenPayloadOmitsFacingDirection(bool useMemoryPack)
    {
        var source = CreateConfiguredNavigator();
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);

        payload = SerializationUtility.RemovePayloadEntry(payload, useMemoryPack, "FrameRequest", "FacingDirection");

        var target = CreateNavigator(new Vector3d(-4, 0, -4), profile: source.NavigationProfile);
        source.Reset();
        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        target.FrameRequest.FacingDirection.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldUseBackwardCompatibleDefaults_WhenPayloadOmitsJumpAffordability(bool useMemoryPack)
    {
        var source = CreateConfiguredNavigator();
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);

        payload = SerializationUtility.RemovePayloadEntry(payload, useMemoryPack, "FrameRequest", "CanAffordJump");

        var target = CreateNavigator(new Vector3d(-4, 0, -4), profile: source.NavigationProfile);
        source.Reset();
        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        target.FrameRequest.CanAffordJump.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldUseDefaultControlledDescentIntent_WhenPayloadOmitsIt(bool useMemoryPack)
    {
        var source = CreateConfiguredNavigator();
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);

        payload = SerializationUtility.RemovePayloadEntry(
            payload,
            useMemoryPack,
            "FrameRequest",
            "IsRequestingControlledDescent");

        var target = CreateNavigator(new Vector3d(-4, 0, -4), profile: source.NavigationProfile);
        source.Reset();
        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        target.FrameRequest.IsRequestingControlledDescent.Should().BeFalse();
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
#endif
    public void RoundTrip_ShouldClearControlledDescent_WhenLoadedConfigurationCannotAdmitIt(
        bool useMemoryPack,
        int invalidConfiguration)
    {
        var source = MockMotorAgentTestFactory.CreateFallingAgent();
        FallLocomotion sourceFall = source.Motor.Handler.Fall;
        sourceFall.CanControlDescent = true;
        sourceFall.ControlledDescentTerminalSpeed = Fixed64.FromFraction(11, 4);
        sourceFall.ControlledDescentDeceleration = Fixed64.FromFraction(9, 4);
        sourceFall.IsControlledDescending = true;
        object payload = SerializationUtility.SerializeRecord(source.Motor, useMemoryPack);
        payload = invalidConfiguration switch
        {
            0 => SerializationUtility.SetPayloadValue(
                payload,
                useMemoryPack,
                false,
                "Handler",
                "Fall",
                "CanControlDescent"),
            1 => SerializationUtility.SetPayloadValue(
                payload,
                useMemoryPack,
                Fixed64.Zero,
                "Handler",
                "Fall",
                "ControlledDescentTerminalSpeed"),
            _ => SerializationUtility.SetPayloadValue(
                payload,
                useMemoryPack,
                Fixed64.Zero,
                "Handler",
                "Fall",
                "ControlledDescentDeceleration")
        };

        var target = MockMotorAgentTestFactory.CreateFallingAgent(
            startPosition: new Vector3d(-2, 0, -2));
        SerializationUtility.PopulateRecord(target.Motor, payload, useMemoryPack);

        FallLocomotion targetFall = target.Motor.Handler.Fall;
        target.Motor.CurrentState.Medium.Should().Be(TraversalMedium.Gas);
        targetFall.IsFalling.Should().BeTrue();
        target.Motor.Handler.Fly!.IsFlying.Should().BeFalse();
        target.Motor.Handler.Climb!.IsClimbing.Should().BeFalse();
        target.Motor.Handler.Water!.IsSwimming.Should().BeFalse();
        targetFall.CanControlDescent.Should().Be(invalidConfiguration != 0);
        targetFall.ControlledDescentTerminalSpeed.Should().Be(
            invalidConfiguration == 1 ? Fixed64.Zero : Fixed64.FromFraction(11, 4));
        targetFall.ControlledDescentDeceleration.Should().Be(
            invalidConfiguration == 2 ? Fixed64.Zero : Fixed64.FromFraction(9, 4));
        targetFall.IsControlledDescending.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldPreserveCoreOnlyControlledDescentWithoutOptionalLocomotions(
        bool useMemoryPack)
    {
        LocomotionProfile profile = LocomotionProfile.CreateCoreOnly();
        var source = MockMotorAgentTestFactory.CreateFallingAgent(profile: profile);
        FallLocomotion sourceFall = source.Motor.Handler.Fall;
        sourceFall.CanControlDescent = true;
        sourceFall.ControlledDescentTerminalSpeed = Fixed64.One;
        sourceFall.ControlledDescentDeceleration = Fixed64.One;
        sourceFall.IsControlledDescending = true;
        object payload = SerializationUtility.SerializeRecord(source.Motor, useMemoryPack);

        var target = MockMotorAgentTestFactory.CreateFallingAgent(profile: profile.CreateForActor());
        Assert.False(target.Motor.Handler.Fall.IsControlledDescending);
        SerializationUtility.PopulateRecord(target.Motor, payload, useMemoryPack);

        target.Motor.Handler.InstalledKinds.Should().Be(LocomotionKind.Core);
        target.Motor.Handler.Fall.IsControlledDescending.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(false, 4)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    [InlineData(true, 4)]
#endif
    public void RoundTrip_ShouldClearControlledDescent_WhenLoadedRuntimeStateCannotAdmitIt(
        bool useMemoryPack,
        int incompatibility)
    {
        var source = MockMotorAgentTestFactory.CreateFallingAgent();
        FallLocomotion sourceFall = source.Motor.Handler.Fall;
        sourceFall.CanControlDescent = true;
        sourceFall.ControlledDescentTerminalSpeed = Fixed64.One;
        sourceFall.ControlledDescentDeceleration = Fixed64.One;
        sourceFall.IsControlledDescending = true;
        switch (incompatibility)
        {
            case 0:
                sourceFall.IsFalling = false;
                break;
            case 1:
                // Refresh now ends braking immediately. Import the incompatible sample below.
                break;
            case 2:
                source.Motor.Handler.Fly!.IsFlying = true;
                break;
            case 3:
                source.Motor.Handler.Climb!.IsClimbing = true;
                break;
            default:
                source.Motor.Handler.Water!.IsSwimming = true;
                break;
        }
        object payload = SerializationUtility.SerializeRecord(source.Motor, useMemoryPack);
        if (incompatibility == 1)
            payload = SerializationUtility.SetPayloadValue(payload, useMemoryPack,
                new TrekCondition { Medium = TraversalMedium.Solid }, "CurrentCondition");

        var target = MockMotorAgentTestFactory.CreateFallingAgent();
        SerializationUtility.PopulateRecord(target.Motor, payload, useMemoryPack);

        target.Motor.Handler.Fall.IsControlledDescending.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldPreserveControlledDescent_WhenLoadedRuntimeStateCanAdmitIt(
        bool useMemoryPack)
    {
        var source = MockMotorAgentTestFactory.CreateFallingAgent();
        FallLocomotion sourceFall = source.Motor.Handler.Fall;
        sourceFall.CanControlDescent = true;
        sourceFall.ControlledDescentTerminalSpeed = Fixed64.One;
        sourceFall.ControlledDescentDeceleration = Fixed64.One;
        sourceFall.IsControlledDescending = true;
        object payload = SerializationUtility.SerializeRecord(source.Motor, useMemoryPack);

        var target = MockMotorAgentTestFactory.CreateFallingAgent();
        SerializationUtility.PopulateRecord(target.Motor, payload, useMemoryPack);

        target.Motor.Handler.Fall.IsFalling.Should().BeTrue();
        target.Motor.Handler.Fall.IsControlledDescending.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldClearTransientState_WhenLocomotionsLoadDisabled(bool useMemoryPack)
    {
        var source = CreateConfiguredMotorAgent();
        object payload = SerializationUtility.SerializeRecord(source.Motor, useMemoryPack);

        payload = SerializationUtility.SetPayloadValue(payload, useMemoryPack, false, "Handler", "Move", "IsEnabled");
        payload = SerializationUtility.SetPayloadValue(payload, useMemoryPack, false, "Handler", "Platform", "IsEnabled");
        payload = SerializationUtility.SetPayloadValue(payload, useMemoryPack, false, "Handler", "Jump", "IsEnabled");
        payload = SerializationUtility.SetPayloadValue(payload, useMemoryPack, false, "Handler", "Fall", "IsEnabled");
        payload = SerializationUtility.SetPayloadValue(payload, useMemoryPack, false, "Handler", "Slide", "IsEnabled");
        payload = SerializationUtility.SetPayloadValue(payload, useMemoryPack, false, "Handler", "Water", "IsEnabled");
        payload = SerializationUtility.SetPayloadValue(payload, useMemoryPack, false, "Handler", "Climb", "IsEnabled");

        var target = MockMotorAgentTestFactory.CreatePlatformAgent(
            startPosition: new Vector3d(-2, 0, -2),
            platformMatrix: MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(-1, 0, -1)),
            motionTransfer: MotionTransfer.PermaLocked);
        NavMotor targetMotor = TestRequire.NotNull(target.Motor);
        SerializationUtility.PopulateRecord(targetMotor, payload, useMemoryPack);
        var targetPlatform = TestRequire.NotNull(targetMotor.Handler.Platform);
        var targetJump = TestRequire.NotNull(targetMotor.Handler.Jump);
        var targetFall = TestRequire.NotNull(targetMotor.Handler.Fall);
        var targetSlide = TestRequire.NotNull(targetMotor.Handler.Slide);
        var targetWater = TestRequire.NotNull(targetMotor.Handler.Water);
        var targetClimb = TestRequire.NotNull(targetMotor.Handler.Climb);

        targetMotor.Handler.Move.IsEnabled.Should().BeFalse();
        targetMotor.Handler.Move.FrameVelocity.Should().Be(Vector3d.Zero);

        targetPlatform.IsEnabled.Should().BeFalse();
        targetPlatform.IsNewPlatform.Should().BeFalse();
        targetPlatform.ActivePlatform.Should().BeNull();
        targetPlatform.PreviousPlatform.Should().BeNull();
        targetPlatform.HoldPlatform.Should().BeNull();
        targetPlatform.MovementTransfer.Should().Be(MotionTransfer.None);
        targetPlatform.ScoutLocalPoint.Should().Be(Vector3d.Zero);
        targetPlatform.ScoutLocalRotation.Should().Be(FixedQuaternion.Identity);
        targetPlatform.PlatformVelocity.Should().Be(Vector3d.Zero);
        targetPlatform.FramePlatformVelocity.Should().Be(Vector3d.Zero);
        targetPlatform.HoldPlatformFrames.Should().Be(0);

        targetJump.IsEnabled.Should().BeFalse();
        targetJump.IsJumping.Should().BeFalse();
        targetJump.IsHoldingJump.Should().BeFalse();
        targetJump.JumpStartTime.Should().Be(Chronicler.Timing.ChronicleTimestamp.Zero);
        targetJump.FrameJumpDirection.Should().Be(Vector3d.Zero);

        targetFall.IsEnabled.Should().BeFalse();
        targetFall.IsFalling.Should().BeFalse();
        targetFall.IsControlledDescending.Should().BeFalse();
        targetFall.FallStart.Should().Be(Fixed64.Zero);

        targetSlide.IsEnabled.Should().BeFalse();
        targetSlide.IsSliding.Should().BeFalse();

        targetWater.IsEnabled.Should().BeFalse();
        targetWater.IsSwimming.Should().BeFalse();
        targetWater.IsDiving.Should().BeFalse();
        targetWater.UnderwaterTimer.Should().Be(Fixed64.Zero);

        targetClimb.IsEnabled.Should().BeFalse();
        targetClimb.IsClimbing.Should().BeFalse();
        targetClimb.IsMantling.Should().BeFalse();
        targetClimb.AttachmentId.Should().BeNull();
    }

    // Continuation comparisons need two live copies of the same actor in independent worlds.
    private static TrailblazerWorldContext CreateReplayContext() =>
        PathTestFactory.CreateContextWithGrid(new Vector3d(-8, -8, -8), new Vector3d(16, 16, 16));

    private static TestNavigator CreateNavigator(
        Vector3d position,
        Fixed64? size = null,
        Fixed64? rootToFootOffsetY = null,
        NavigationAgentProfile? profile = null,
        TrailblazerWorldContext? context = null)
    {
        Fixed64 bodySize = size ?? (Fixed64)2;
        NavigationAgentProfile defaultProfile = PathTestFactory.DefaultNavigationProfile;
        NavigationAgentProfile navigationProfile = profile ?? new NavigationAgentProfile(
            new KinematicBodyShape(
                bodySize * Fixed64.Half,
                bodySize,
                rootToFootOffsetY ?? defaultProfile.Shape.RootToFootOffsetY),
            defaultProfile.MaxStepUp,
            defaultProfile.MaxDropDown,
            defaultProfile.AllowedMedia,
            defaultProfile.Capabilities);
        var navigator = new TestNavigator(context ?? TestWorld.Context);
        navigator.Setup(
            position,
            navigationProfile,
            rotation: FixedQuaternion.FromAxisAngle(Vector3d.Up, (Fixed64)0.25f),
            velocity: new Vector3d(1, 0, 1));
        navigator.Initialize(new TrekCondition()
        {
            Medium = TraversalMedium.Solid,
            SurfaceLevel = Fixed64.Zero,
            GroundState = new GroundCondition()
        });
        return navigator;
    }

    private static void ApplyGuidedRequest(TestNavigator navigator, Fixed64? arrivalRadius = null)
    {
        PathQuery query = new(
            new NavigationEndpoint(navigator.FootPosition),
            new NavigationEndpoint(new Vector3d(2, 0, 0)),
            navigator.NavigationProfile,
            new NavigationAreaPolicyKey("guided-wire", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
            PathAlgorithm.AStar,
            new NavigationWorkBudget(8, 8, 8, 8, 8, 1, 1, 1, 1, 1, 1),
            allowTransitions: true,
            arrivalRadius: arrivalRadius);
        navigator.ApplyGuidedTrekRequest(query);
    }

    private static MockMotorAgent CreateConfiguredMotorAgent()
    {
        var source = MockMotorAgentTestFactory.CreatePlatformAgent(
            startPosition: new Vector3d(2, 0, 3),
            platformMatrix: MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(4, 0, 5)),
            motionTransfer: MotionTransfer.PermaTransfer);
        NavMotor motor = TestRequire.NotNull(source.Motor);
        var jump = TestRequire.NotNull(motor.Handler.Jump);
        var fall = TestRequire.NotNull(motor.Handler.Fall);
        var slide = TestRequire.NotNull(motor.Handler.Slide);
        var water = TestRequire.NotNull(motor.Handler.Water);
        var fly = TestRequire.NotNull(motor.Handler.Fly);
        var platform = TestRequire.NotNull(motor.Handler.Platform);

        motor.Handler.IsInControl = false;
        motor.Handler.Move.Speeds = new TrekSpeeds(Fixed64.Quarter, Fixed64.Half, Fixed64.FromFraction(7, 4));
        motor.Handler.Move.FrameVelocity = new Vector3d(1, 2, 3);

        jump.MaxJumpCount = 2;
        jump.RegisterJump();
        jump.FrameJumpDirection = new Vector3d(0, 1, 1).Normalized;
        jump.StartCooldown();

        fall.IsFalling = true;
        fall.CanControlDescent = true;
        fall.ControlledDescentTerminalSpeed = Fixed64.FromFraction(11, 4);
        fall.ControlledDescentDeceleration = Fixed64.FromFraction(9, 4);
        fall.ControlledDescentControlMultiplier = Fixed64.FromFraction(7, 8);
        fall.FallStart = (Fixed64)9;

        slide.IsSliding = true;

        water.IsSwimming = true;
        water.IsDiving = true;
        water.UnderwaterTimer = (Fixed64)7;

        fly.Speeds = TrekSpeeds.FromMaximum((Fixed64)2.5f);
        fly.GravityCompensation = (Fixed64)0.75f;
        fly.IsFlying = true;

        var holdPlatform = new PlatformSnapshot(9, MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(6, 0, 6)));
        platform.IsNewPlatform = true;
        platform.PreviousPlatform = new PlatformSnapshot(8, MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(3, 0, 3)));
        platform.SetHoldPlatform(holdPlatform);
        platform.TickHoldOnPlatform();
        platform.ScoutLocalPoint = new Vector3d(1, 0, 1);
        platform.ScoutLocalRotation = FixedQuaternion.FromAxisAngle(Vector3d.Up, (Fixed64)0.25f);
        platform.PlatformVelocity = new Vector3d(5, 0, 0);
        platform.FramePlatformVelocity = new Vector3d(2, 0, 0);

        return source;
    }

    private static TestNavigator CreateConfiguredNavigator()
    {
        var source = CreateNavigator(new Vector3d(2, 0, 2), rootToFootOffsetY: (Fixed64)0.75f);
        NavMotor motor = TestRequire.NotNull(source.Motor);
        NavTurning turning = TestRequire.NotNull(source.Turning);
        var platform = TestRequire.NotNull(motor.Handler.Platform);
        var jump = TestRequire.NotNull(motor.Handler.Jump);
        var fall = TestRequire.NotNull(motor.Handler.Fall);
        var fly = TestRequire.NotNull(motor.Handler.Fly);
        var climb = TestRequire.NotNull(motor.Handler.Climb);
        source.ApplyInputTrekRequest(
            Vector3d.Right,
            TrekSpeed.Moderate,
            isRequestingJump: true,
            isRequestingControlledDescent: true,
            facingDirection: Vector3d.Forward,
            canAffordJump: false);
        source.SetGroundContact(
            surfaceLevel: Fixed64.Zero,
            surfaceNormal: Vector3d.Up,
            platform: new PlatformSnapshot(12, MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(1, 0, 1))),
            surfaceFriction: (Fixed64)0.15f,
            motionTransfer: MotionTransfer.PermaLocked,
            updateMotorState: true);

        source.FaceMovement = false;
        motor.Handler.Move.FrameVelocity = new Vector3d(1, 0, 2);
        platform.ActivePlatform = new PlatformSnapshot(12, MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(1, 0, 1)));
        platform.MovementTransfer = MotionTransfer.PermaLocked;
        platform.ScoutLocalPoint = new Vector3d(0, 0, 1);
        platform.ScoutLocalRotation = FixedQuaternion.FromAxisAngle(Vector3d.Up, (Fixed64)0.5f);
        jump.RegisterJump();
        jump.FrameJumpDirection = Vector3d.Up;
        fall.IsFalling = true;
        fall.FallStart = (Fixed64)10;
        fly.GravityCompensation = (Fixed64)0.8f;
        fly.IsFlying = true;
        climb.IsClimbing = true;
        climb.ActiveClimbKind = ClimbAffordanceKind.Surface;
        climb.AttachmentId = 21;
        climb.AttachmentPoint = new Vector3d(2, 1, 2);
        climb.AttachedSurfaceNormal = Vector3d.Left;
        climb.AttachedUpDirection = Vector3d.Up;
        turning.CanTurn = false;
        turning.Settings = TurnSettings.Interpolated(Fixed64.FromFraction(7, 20));

        return source;
    }

    private static void RegisterHeightmapSurface(
        string name,
        int height,
        Fixed64 minSelectionY,
        Fixed64 maxSelectionY)
    {
        HeightmapSurface surface = HeightmapSurface.FromHeights(
            name,
            new Fixed64[1, 1] { { (Fixed64)height } },
            Vector3d.Zero,
            Fixed64.One,
            new HeightmapCompression(Fixed64.Zero, Fixed64.One));

        TestWorld.Context.Heightmaps.Register(surface, minSelectionY, maxSelectionY).Should().BeTrue();
    }

    private static void AssertMotorStateMatches(NavMotor expected, NavMotor actual)
    {
        var expectedHandler = expected.Handler;
        var actualHandler = actual.Handler;
        var expectedJump = TestRequire.NotNull(expectedHandler.Jump);
        var actualJump = TestRequire.NotNull(actualHandler.Jump);
        var expectedFall = TestRequire.NotNull(expectedHandler.Fall);
        var actualFall = TestRequire.NotNull(actualHandler.Fall);
        var expectedSlide = TestRequire.NotNull(expectedHandler.Slide);
        var actualSlide = TestRequire.NotNull(actualHandler.Slide);
        var expectedWater = TestRequire.NotNull(expectedHandler.Water);
        var actualWater = TestRequire.NotNull(actualHandler.Water);
        var expectedFly = TestRequire.NotNull(expectedHandler.Fly);
        var actualFly = TestRequire.NotNull(actualHandler.Fly);
        var expectedClimb = TestRequire.NotNull(expectedHandler.Climb);
        var actualClimb = TestRequire.NotNull(actualHandler.Climb);
        var expectedPlatform = TestRequire.NotNull(expectedHandler.Platform);
        var actualPlatform = TestRequire.NotNull(actualHandler.Platform);

        actual.IsInitialized.Should().Be(expected.IsInitialized);
        actual.CurrentState.ToTrekCondition().Medium.Should().Be(expected.CurrentState.ToTrekCondition().Medium);
        actual.CurrentState.ToTrekCondition().SurfaceLevel.Should().Be(expected.CurrentState.ToTrekCondition().SurfaceLevel);
        actual.CurrentState.ToTrekCondition().CeilingLevel.Should().Be(expected.CurrentState.ToTrekCondition().CeilingLevel);
        actual.CurrentState.PreviousState.Should().Be(expected.CurrentState.PreviousState);

        actualHandler.IsInControl.Should().Be(expectedHandler.IsInControl);

        actualHandler.Move.IsEnabled.Should().Be(expectedHandler.Move.IsEnabled);
        actualHandler.Move.FrameVelocity.Should().Be(expectedHandler.Move.FrameVelocity);
        actualHandler.Move.Speeds.Should().Be(expectedHandler.Move.Speeds);

        actualJump.IsJumping.Should().Be(expectedJump.IsJumping);
        actualJump.IsHoldingJump.Should().Be(expectedJump.IsHoldingJump);
        actualJump.JumpStartTime.Should().Be(expectedJump.JumpStartTime);
        actualJump.FrameJumpDirection.Should().Be(expectedJump.FrameJumpDirection);
        actualJump.CanJump.Should().Be(expectedJump.CanJump);

        actualFall.IsFalling.Should().Be(expectedFall.IsFalling);
        actualFall.IsControlledDescending.Should().Be(expectedFall.IsControlledDescending);
        actualFall.CanControlDescent.Should().Be(expectedFall.CanControlDescent);
        actualFall.ControlledDescentTerminalSpeed.Should().Be(expectedFall.ControlledDescentTerminalSpeed);
        actualFall.ControlledDescentDeceleration.Should().Be(expectedFall.ControlledDescentDeceleration);
        actualFall.ControlledDescentControlMultiplier.Should().Be(expectedFall.ControlledDescentControlMultiplier);
        actualFall.FallStart.Should().Be(expectedFall.FallStart);

        actualSlide.IsSliding.Should().Be(expectedSlide.IsSliding);

        actualWater.IsSwimming.Should().Be(expectedWater.IsSwimming);
        actualWater.IsDiving.Should().Be(expectedWater.IsDiving);
        actualWater.UnderwaterTimer.Should().Be(expectedWater.UnderwaterTimer);

        actualFly.IsEnabled.Should().Be(expectedFly.IsEnabled);
        actualFly.Speeds.Fast.Should().Be(expectedFly.Speeds.Fast);
        actualFly.GravityCompensation.Should().Be(expectedFly.GravityCompensation);
        actualFly.IsFlying.Should().Be(expectedFly.IsFlying);

        actualClimb.IsEnabled.Should().Be(expectedClimb.IsEnabled);
        actualClimb.CanClimb.Should().Be(expectedClimb.CanClimb);
        actualClimb.IsClimbing.Should().Be(expectedClimb.IsClimbing);
        actualClimb.IsMantling.Should().Be(expectedClimb.IsMantling);
        actualClimb.ActiveClimbKind.Should().Be(expectedClimb.ActiveClimbKind);
        actualClimb.AttachmentId.Should().Be(expectedClimb.AttachmentId);
        actualClimb.AttachmentPoint.Should().Be(expectedClimb.AttachmentPoint);
        actualClimb.AttachedSurfaceNormal.Should().Be(expectedClimb.AttachedSurfaceNormal);
        actualClimb.AttachedUpDirection.Should().Be(expectedClimb.AttachedUpDirection);

        actualPlatform.IsNewPlatform.Should().Be(expectedPlatform.IsNewPlatform);
        actualPlatform.MovementTransfer.Should().Be(expectedPlatform.MovementTransfer);
        actualPlatform.ScoutLocalPoint.Should().Be(expectedPlatform.ScoutLocalPoint);
        actualPlatform.ScoutLocalRotation.Should().Be(expectedPlatform.ScoutLocalRotation);
        actualPlatform.PlatformVelocity.Should().Be(expectedPlatform.PlatformVelocity);
        actualPlatform.FramePlatformVelocity.Should().Be(expectedPlatform.FramePlatformVelocity);
        actualPlatform.HoldPlatformFrames.Should().Be(expectedPlatform.HoldPlatformFrames);

        var actualActivePlatform = TestRequire.NotNull(actualPlatform.ActivePlatform);
        var expectedActivePlatform = TestRequire.NotNull(expectedPlatform.ActivePlatform);
        actualActivePlatform.Id.Should().Be(expectedActivePlatform.Id);
        actualActivePlatform.Transform.Should().Be(expectedActivePlatform.Transform);

        actualPlatform.PreviousPlatform?.Id.Should().Be(expectedPlatform.PreviousPlatform?.Id);
        actualPlatform.PreviousPlatform?.Transform.Should().Be(expectedPlatform.PreviousPlatform?.Transform);
        actualPlatform.HoldPlatform?.Id.Should().Be(expectedPlatform.HoldPlatform?.Id);
        actualPlatform.HoldPlatform?.Transform.Should().Be(expectedPlatform.HoldPlatform?.Transform);
    }

    private static void AssertTurningStateMatches(NavTurning expected, NavTurning actual)
    {
        actual.CanTurn.Should().Be(expected.CanTurn);
        actual.Settings.Should().Be(expected.Settings);
        actual.TargetReached.Should().Be(expected.TargetReached);
        actual.HasPendingTurn.Should().Be(expected.HasPendingTurn);
        actual.TargetRotation.Should().Be(expected.TargetRotation);
    }
}
