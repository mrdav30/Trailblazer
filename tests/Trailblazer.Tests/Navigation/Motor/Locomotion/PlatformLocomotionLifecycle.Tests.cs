using System;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation.Motor;
using Trailblazer.Support;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

[Collection("TrailblazerCollection")]
public sealed class PlatformLocomotionLifecycleTests : IDisposable
{
    public void Dispose()
    {
        TestWorld.Reset();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void PropertiesAndHoldTick_ShouldReflectDisabledAndSamePlatformState()
    {
        var locomotion = new PlatformLocomotion();
        PlatformSnapshot activePlatform = new(1, MockMotorAgentTestFactory.CreatePlatformTransform());

        locomotion.IsActive.Should().BeFalse();
        locomotion.IsHoldingPlatform.Should().BeFalse();
        locomotion.InertiaApplied.Should().BeFalse();

        locomotion.ActivePlatform = activePlatform;
        locomotion.MovementTransfer = MotionTransfer.InitTransfer;
        locomotion.IsActive.Should().BeTrue();
        locomotion.InertiaApplied.Should().BeTrue();

        locomotion.MovementTransfer = MotionTransfer.PermaTransfer;
        locomotion.InertiaApplied.Should().BeTrue();

        locomotion.SetHoldPlatform(activePlatform);
        locomotion.IsHoldingPlatform.Should().BeTrue();
        locomotion.TickHoldOnPlatform().Should().BeFalse();
        locomotion.TickHoldOnPlatform().Should().BeFalse();
        locomotion.HoldPlatformFrames.Should().Be(0);

        locomotion.IsEnabled = false;
        locomotion.IsActive.Should().BeFalse();
        locomotion.IsHoldingPlatform.Should().BeFalse();
        locomotion.InertiaApplied.Should().BeFalse();
    }

    [Fact]
    public void TickHoldOnPlatform_ShouldReleaseAfterExactLimit_WhenHeldPlatformChanged()
    {
        var locomotion = new PlatformLocomotion
        {
            ActivePlatform = new PlatformSnapshot(1, MockMotorAgentTestFactory.CreatePlatformTransform())
        };
        locomotion.SetHoldPlatform(new PlatformSnapshot(
            2,
            MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(1, 0, 0))));

        locomotion.TickHoldOnPlatform().Should().BeFalse();
        locomotion.TickHoldOnPlatform().Should().BeTrue();
        locomotion.HoldPlatformFrames.Should().Be(0);
    }

    [Fact]
    public void TickHoldOnPlatform_ShouldReleaseAfterExactLimit_WhenActivePlatformDisappears()
    {
        var locomotion = new PlatformLocomotion();
        locomotion.SetHoldPlatform(new PlatformSnapshot(
            2,
            MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(1, 0, 0))));

        locomotion.TickHoldOnPlatform().Should().BeFalse();
        locomotion.TickHoldOnPlatform().Should().BeTrue();
        locomotion.HoldPlatformFrames.Should().Be(0);
    }

    [Fact]
    public void UpdatePlatformVelocity_ShouldRejectUnboundKinematicPlatformState()
    {
        var locomotion = new PlatformLocomotion
        {
            ActivePlatform = new PlatformSnapshot(1, MockMotorAgentTestFactory.CreatePlatformTransform())
        };

        locomotion.Invoking(value => value.UpdatePlatformVelocity())
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*TrailblazerWorldContext*");
    }

    [Fact]
    public void UpdatePlatformVelocity_ShouldRespectDisabledAndInactiveSnapshots()
    {
        var locomotion = new PlatformLocomotion
        {
            PlatformVelocity = Vector3d.Right
        };

        locomotion.IsEnabled = false;
        locomotion.UpdatePlatformVelocity();
        locomotion.PlatformVelocity.Should().Be(Vector3d.Zero);
        locomotion.ActivePlatform.Should().BeNull();

        locomotion.IsEnabled = true;
        locomotion.ActivePlatform = new PlatformSnapshot(2, MockMotorAgentTestFactory.CreatePlatformTransform(), inert: true);
        locomotion.UpdatePlatformVelocity();
        locomotion.PlatformVelocity.Should().Be(Vector3d.Zero);
    }

    [Fact]
    public void UpdatePlatformVelocity_AndInfluence_ShouldUseTransformDeltaAndRotationBranches()
    {
        var locomotion = TestWorld.Bind(new PlatformLocomotion
        {
            HeightAdjust = Fixed64.Zero,
            ActivePlatform = new PlatformSnapshot(1, MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(2, 0, 0))),
            PreviousPlatform = new PlatformSnapshot(1, MockMotorAgentTestFactory.CreatePlatformTransform(Vector3d.Zero)),
            ScoutLocalPoint = Vector3d.Zero
        });

        locomotion.UpdatePlatformVelocity();

        locomotion.PlatformVelocity.X.Should().Be((Fixed64)2 * TestWorld.Context.InvDeltaTime);

        locomotion.GetPlatformInfluence(
            Vector3d.Zero,
            FixedQuaternion.Identity,
            out Vector3d positionDelta,
            out FixedQuaternion rotationDelta);

        positionDelta.Should().Be(new Vector3d(2, 0, 0));
        rotationDelta.Should().Be(FixedQuaternion.Identity);

        FixedQuaternion turn = FixedQuaternion.FromAxisAngle(Vector3d.Up, (Fixed64)0.5f);
        locomotion.ActivePlatform = new PlatformSnapshot(1, MockMotorAgentTestFactory.CreatePlatformTransform(Vector3d.Zero, turn));

        locomotion.GetPlatformInfluence(
            Vector3d.Zero,
            FixedQuaternion.Identity,
            out _,
            out FixedQuaternion rotatedDelta);

        Fixed64 tolerance = Fixed64.FromRaw(0x00020000);
        (rotatedDelta.X - turn.X).Abs().Should().BeLessThan(tolerance);
        (rotatedDelta.Y - turn.Y).Abs().Should().BeLessThan(tolerance);
        (rotatedDelta.Z - turn.Z).Abs().Should().BeLessThan(tolerance);
        (rotatedDelta.W - turn.W).Abs().Should().BeLessThan(tolerance);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HandlePlatformChange_ShouldRefreshSamePlatformTransform_AndPreservePreviousAttachment(bool hasHistory)
    {
        Fixed4x4 originalTransform = MockMotorAgentTestFactory.CreatePlatformTransform(Vector3d.Zero);
        Fixed4x4 refreshedTransform = MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(3, 0, 0));
        var locomotion = new PlatformLocomotion
        {
            HeightAdjust = Fixed64.Zero,
            ActivePlatform = new PlatformSnapshot(1, originalTransform),
            PreviousPlatform = hasHistory ? new PlatformSnapshot(1, originalTransform) : null
        };

        locomotion.HandlePlatformChange(new GroundCondition
        {
            Platform = new PlatformSnapshot(1, refreshedTransform),
            MotionTransferState = MotionTransfer.PermaLocked
        });

        locomotion.MovementTransfer.Should().Be(MotionTransfer.PermaLocked);
        Assert.NotNull(locomotion.ActivePlatform);
        locomotion.ActivePlatform!.Value.Transform.Translation.Should().Be(refreshedTransform.Translation);
        Assert.NotNull(locomotion.PreviousPlatform);
        locomotion.PreviousPlatform!.Value.Transform.Translation.Should().Be(originalTransform.Translation);
        locomotion.IsNewPlatform.Should().BeFalse();

        locomotion.HandlePlatformMovement(Vector3d.Zero, FixedQuaternion.Identity);
        locomotion.ScoutLocalPoint.Should().Be(Vector3d.Zero);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StationaryAttachment_ShouldSyncExactPointAndInvalidateItWhenReplaced(bool derived)
    {
        Fixed4x4 transform = MockMotorAgentTestFactory.CreatePlatformTransform(
            new Vector3d(2, 0, 0), FixedQuaternion.FromAxisAngle(Vector3d.Up, Fixed64.PiOver4));
        Vector3d foot = new(Fixed64.FromFraction(1, 3), Fixed64.Zero, Fixed64.FromFraction(1, 7));
        PlatformSnapshot platform = new(1, transform);
        PlatformLocomotion source = derived ? new DerivedPlatformLocomotion() : new PlatformLocomotion();
        source.ActivePlatform = platform;
        source.SetHoldPlatform(platform);
        source.TickHoldOnPlatform();
        source.HandlePlatformMovement(foot, FixedQuaternion.Identity);
        PlatformLocomotion target = derived ? new DerivedPlatformLocomotion() : new PlatformLocomotion();
        ITransientExtensions.SyncTransientState(target, source);
        ITransientExtensions.SyncTransientState(target, target);
        target.HoldPlatformFrames.Should().Be(1);

        target.ActivePlatform = platform;
        target.GetPlatformInfluence(foot, FixedQuaternion.Identity, out Vector3d carry, out _);
        carry.Should().Be(Vector3d.Zero);

        Vector3d displacedFoot = foot + Vector3d.Right * Fixed64.FromRaw(1);
        target.GetPlatformInfluence(displacedFoot, FixedQuaternion.Identity, out carry, out _);
        carry.Should().Be(foot - displacedFoot);

        Vector3d projectedFoot = transform.TransformPoint(target.ScoutLocalPoint) - Vector3d.Up * target.HeightAdjust;
        projectedFoot.Should().NotBe(foot);
        target.ActivePlatform = new PlatformSnapshot(2, transform);
        target.GetPlatformInfluence(foot, FixedQuaternion.Identity, out carry, out _);
        carry.Should().Be(projectedFoot - foot);

        ITransientExtensions.SyncTransientState(target, source);
        target.ScoutLocalPoint = Vector3d.Zero;
        target.GetPlatformInfluence(foot, FixedQuaternion.Identity, out carry, out _);
        carry.Should().Be(transform.Translation - Vector3d.Up * target.HeightAdjust - foot);

        ITransientExtensions.SyncTransientState(target, source);
        target.ActivePlatform = new PlatformSnapshot(1, transform, inert: true);
        target.GetPlatformInfluence(foot, FixedQuaternion.Identity, out carry, out _);
        carry.Should().Be(projectedFoot - foot);

        ITransientExtensions.SyncTransientState(target, source);
        target.ClearTransientState();
        target.HoldPlatformFrames.Should().Be(0);
        target.GetPlatformInfluence(foot, FixedQuaternion.Identity, out carry, out _);
        carry.Should().Be(-foot - Vector3d.Up * target.HeightAdjust);
    }

    [Fact]
    public void ClearTransientState_ShouldResetInheritedHoldCounter()
    {
        var locomotion = new DerivedPlatformLocomotion();
        locomotion.SetHoldPlatform(new PlatformSnapshot(1, Fixed4x4.Identity));
        locomotion.TickHoldOnPlatform();
        locomotion.HoldPlatformFrames.Should().Be(1);

        locomotion.ClearTransientState();

        locomotion.HoldPlatformFrames.Should().Be(0);
        locomotion.HoldPlatform.Should().BeNull();
    }

    private sealed class DerivedPlatformLocomotion : PlatformLocomotion;

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void StationaryAttachmentRecord_ShouldValidateExactPointAndAllowLegacyLocalPoint(bool useMemoryPack)
    {
        Fixed4x4 transform = MockMotorAgentTestFactory.CreatePlatformTransform(
            new Vector3d(2, 0, 0), FixedQuaternion.FromAxisAngle(Vector3d.Up, Fixed64.PiOver4));
        Vector3d foot = new(Fixed64.FromFraction(1, 3), Fixed64.Zero, Fixed64.FromFraction(1, 7));
        var locomotion = new PlatformLocomotion { ActivePlatform = new PlatformSnapshot(1, transform) };
        locomotion.HandlePlatformMovement(foot, FixedQuaternion.Identity);
        object record = SerializationUtility.SerializeRecord(locomotion, useMemoryPack);

        object inconsistent = SerializationUtility.SetPayloadValue(record, useMemoryPack, Vector3d.Zero, "ScoutLocalPoint");
        inconsistent = SerializationUtility.SetPayloadValue(inconsistent, useMemoryPack, false, "IsEnabled");
        inconsistent = SerializationUtility.SetPayloadValue(inconsistent, useMemoryPack, Fixed64.Zero, "HeightAdjust");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(locomotion, inconsistent, useMemoryPack));
        locomotion.IsEnabled.Should().BeTrue();
        locomotion.HeightAdjust.Should().Be(PlatformLocomotion.DefaultHeightAdjust);
        object missingCarrier = SerializationUtility.RemovePayloadEntry(record, useMemoryPack, "ActivePlatform");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(locomotion, missingCarrier, useMemoryPack));

        object legacy = SerializationUtility.RemovePayloadEntry(record, useMemoryPack, "StationaryAttachmentPoint");
        SerializationUtility.PopulateRecord(locomotion, legacy, useMemoryPack);
        locomotion.GetPlatformInfluence(foot, FixedQuaternion.Identity, out Vector3d carry, out _);
        carry.Should().Be(transform.TransformPoint(locomotion.ScoutLocalPoint) - (foot + Vector3d.Up * locomotion.HeightAdjust));
        locomotion.HandlePlatformMovement(foot, FixedQuaternion.Identity);
        locomotion.GetPlatformInfluence(foot, FixedQuaternion.Identity, out carry, out _);
        carry.Should().Be(Vector3d.Zero);
    }


    [Fact]
    public void HandlePlatformChange_ShouldClearHoldAndTransfer_WhenSurfaceStopsSupportingKinematicMotion()
    {
        var locomotion = new PlatformLocomotion
        {
            ActivePlatform = new PlatformSnapshot(1, MockMotorAgentTestFactory.CreatePlatformTransform()),
            MovementTransfer = MotionTransfer.PermaTransfer
        };
        locomotion.SetHoldPlatform(new PlatformSnapshot(2, MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(1, 0, 0))));

        locomotion.HandlePlatformChange(new GroundCondition
        {
            Platform = new PlatformSnapshot(3, MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(5, 0, 0)), inert: true),
            MotionTransferState = MotionTransfer.PermaTransfer
        });

        locomotion.ActivePlatform.Should().BeNull();
        locomotion.HoldPlatform.Should().BeNull();
        locomotion.MovementTransfer.Should().Be(MotionTransfer.None);
        locomotion.HoldPlatformFrames.Should().Be(0);
    }

    [Fact]
    public void GetPlatformInfluence_AndHandlePlatformMovement_ShouldUseIdentityFallback_WhenNoActivePlatformExists()
    {
        var locomotion = new PlatformLocomotion
        {
            HeightAdjust = Fixed64.Half
        };

        locomotion.GetPlatformInfluence(
            new Vector3d(1, 2, 3),
            FixedQuaternion.Identity,
            out Vector3d positionDelta,
            out FixedQuaternion rotationDelta);

        rotationDelta.Should().Be(FixedQuaternion.Identity);
        positionDelta.Should().Be(new Vector3d(-(Fixed64)1, -(Fixed64)2.5f, -(Fixed64)3));

        locomotion.HandlePlatformMovement(new Vector3d(1, 2, 3), FixedQuaternion.Identity);

        locomotion.ScoutLocalPoint.Should().Be(new Vector3d((Fixed64)1, (Fixed64)2.5f, (Fixed64)3));
        locomotion.ScoutLocalRotation.Should().Be(FixedQuaternion.Identity);
    }

    [Fact]
    public void UpdatePlatformVelocity_ShouldUseWorldOrigin_WhenPreviousPlatformIsMissing()
    {
        var locomotion = TestWorld.Bind(new PlatformLocomotion
        {
            ActivePlatform = new PlatformSnapshot(1, MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(2, 0, 0))),
            PreviousPlatform = null,
            ScoutLocalPoint = Vector3d.Zero,
            IsNewPlatform = false
        });

        locomotion.UpdatePlatformVelocity();

        locomotion.PlatformVelocity.Should().Be(new Vector3d((Fixed64)2 * TestWorld.Context.InvDeltaTime, Fixed64.Zero, Fixed64.Zero));
        locomotion.PreviousPlatform.Should().Be(locomotion.ActivePlatform);
        locomotion.IsNewPlatform.Should().BeFalse();
    }

    [Fact]
    public void TickHoldOnPlatform_AndHandlePlatformChange_ShouldRespectNoHoldAndDisabledEarlyReturn()
    {
        PlatformSnapshot activePlatform = new(1, MockMotorAgentTestFactory.CreatePlatformTransform());
        var locomotion = new PlatformLocomotion
        {
            ActivePlatform = activePlatform,
            FramePlatformVelocity = Vector3d.Right
        };

        locomotion.TickHoldOnPlatform().Should().BeFalse();

        locomotion.IsEnabled = false;
        locomotion.ActivePlatform = activePlatform;
        locomotion.FramePlatformVelocity = Vector3d.Right;
        locomotion.HandlePlatformChange(new GroundCondition
        {
            Platform = new PlatformSnapshot(2, MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(5, 0, 0))),
            MotionTransferState = MotionTransfer.PermaTransfer
        });

        locomotion.ActivePlatform.Should().Be(activePlatform);
        locomotion.FramePlatformVelocity.Should().Be(Vector3d.Right);
    }
}
