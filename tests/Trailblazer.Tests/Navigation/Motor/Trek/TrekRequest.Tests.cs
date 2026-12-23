using System;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public class TrekRequestTests
{
    [Fact]
    public void Rotation_ShouldUseIdentityForDefaultAndRejectExplicitZeroBeforeUpdate()
    {
        TrekRequest request = default;
        request.Rotation.Should().Be(FixedQuaternion.Identity);
        Assert.Equal(request, request.Clone());
        request.Rotation = FixedQuaternion.Identity;
        Assert.Equal(default, request);
        Assert.Throws<ArgumentException>(() => request.Rotation = FixedQuaternion.Zero);
        Assert.Throws<ArgumentException>(() =>
            request.SetTransientState(Vector3d.Right, Vector3d.Up, FixedQuaternion.Zero, Vector3d.Forward));
        request.Origin.Should().Be(Vector3d.Zero);
        request.FootPosition.Should().BeNull();
        request.Rotation.Should().Be(FixedQuaternion.Identity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SetRequest_ShouldNormalizeMissingOrZeroFacingDirection(bool useNull)
    {
        var request = new TrekRequest();
        Vector3d? facingDirection = useNull ? null : Vector3d.Zero;

        request.SetRequest(
            Vector3d.Right,
            TrekSpeed.Moderate,
            isRequestingJump: false,
            isRequestingFlight: false,
            isRequestingSwim: false,
            isRequestingClimb: false,
            facingDirection: facingDirection,
            isRequestingControlledDescent: false);

        request.Direction.Should().Be(Vector3d.Right);
        request.FacingDirection.Should().BeNull();
    }

    [Fact]
    public void Clone_ShouldCopyFrameState()
    {
        var request = new TrekRequest
        {
            Origin = new Vector3d(1, 2, 3),
            Rotation = FixedQuaternion.FromAxisAngle(Vector3d.Up, Fixed64.FromRaw(0x10000000L)),
            Direction = Vector3d.Forward,
            FacingDirection = Vector3d.Right,
            Speed = TrekSpeed.Fast,
            IsRequestingJump = true,
            IsHoldingJump = true,
            CanAffordJump = false,
            IsRequestingFlight = true,
            IsRequestingControlledDescent = true,
            IsRequestingSwim = true,
            IsRequestingClimb = true
        };

        TrekRequest clone = request.Clone();

        clone.Should().NotBeSameAs(request);
        clone.Origin.Should().Be(request.Origin);
        clone.FootPosition.Should().Be(request.FootPosition);
        clone.Rotation.Should().Be(request.Rotation);
        clone.Direction.Should().Be(request.Direction);
        clone.FacingDirection.Should().Be(request.FacingDirection);
        clone.Speed.Should().Be(request.Speed);
        clone.IsRequestingJump.Should().Be(request.IsRequestingJump);
        clone.IsHoldingJump.Should().Be(request.IsHoldingJump);
        clone.CanAffordJump.Should().Be(request.CanAffordJump);
        clone.IsRequestingFlight.Should().Be(request.IsRequestingFlight);
        clone.IsRequestingControlledDescent.Should().Be(request.IsRequestingControlledDescent);
        clone.IsRequestingSwim.Should().Be(request.IsRequestingSwim);
        clone.IsRequestingClimb.Should().Be(request.IsRequestingClimb);
    }

    [Fact]
    public void Reset_ShouldClearFrameLocalState()
    {
        var request = new TrekRequest
        {
            Origin = new Vector3d(1, 2, 3),
            Rotation = FixedQuaternion.FromAxisAngle(Vector3d.Up, Fixed64.FromRaw(0x10000000L)),
            Direction = Vector3d.Right,
            FacingDirection = Vector3d.Forward,
            Speed = TrekSpeed.Moderate,
            IsRequestingJump = true,
            IsHoldingJump = true,
            CanAffordJump = true,
            IsRequestingFlight = true,
            IsRequestingControlledDescent = true,
            IsRequestingSwim = true,
            IsRequestingClimb = true,
            FootPosition = new Vector3d(1, 1, 3)
        };

        request.Reset();

        request.Origin.Should().Be(Vector3d.Zero);
        request.FootPosition.Should().BeNull();
        request.Rotation.Should().Be(FixedQuaternion.Identity);
        request.Direction.Should().Be(Vector3d.Zero);
        request.FacingDirection.Should().BeNull();
        request.Speed.Should().Be(TrekSpeed.Stationary);
        request.IsRequestingJump.Should().BeFalse();
        request.IsHoldingJump.Should().BeFalse();
        request.CanAffordJump.Should().BeTrue();
        request.IsRequestingFlight.Should().BeFalse();
        request.IsRequestingControlledDescent.Should().BeFalse();
        request.IsRequestingSwim.Should().BeFalse();
        request.IsRequestingClimb.Should().BeFalse();
    }

    [Fact]
    public void ResetTransient_ShouldPreserveFacingDirection()
    {
        var request = new TrekRequest
        {
            Origin = new Vector3d(1, 2, 3),
            FootPosition = new Vector3d(1, 1, 3),
            Rotation = FixedQuaternion.FromAxisAngle(Vector3d.Up, Fixed64.FromRaw(0x10000000L)),
            Direction = Vector3d.Left,
            FacingDirection = Vector3d.Forward,
            Speed = TrekSpeed.Fast,
            IsRequestingJump = true,
            IsHoldingJump = true,
            CanAffordJump = false,
            IsRequestingFlight = true,
            IsRequestingControlledDescent = true,
            IsRequestingSwim = true,
            IsRequestingClimb = true
        };

        request.ResetTransient();

        request.Origin.Should().Be(Vector3d.Zero);
        request.FootPosition.Should().BeNull();
        request.Rotation.Should().Be(FixedQuaternion.Identity);
        request.Direction.Should().Be(Vector3d.Zero);
        request.FacingDirection.Should().Be(Vector3d.Forward);
        request.Speed.Should().Be(TrekSpeed.Fast);
        request.IsRequestingJump.Should().BeFalse();
        request.IsHoldingJump.Should().BeFalse();
        request.CanAffordJump.Should().BeTrue();
        request.IsRequestingFlight.Should().BeTrue();
        request.IsRequestingControlledDescent.Should().BeTrue();
        request.IsRequestingSwim.Should().BeTrue();
        request.IsRequestingClimb.Should().BeFalse();
    }

    [Fact]
    public void SetRequest_ShouldPreserveExistingPositionalActionOrdering()
    {
        var request = new TrekRequest();

        request.SetRequest(
            Vector3d.Right,
            TrekSpeed.Fast,
            true,
            true,
            true,
            true,
            Vector3d.Forward,
            false);

        request.IsRequestingJump.Should().BeTrue();
        request.IsHoldingJump.Should().BeFalse();
        request.IsRequestingFlight.Should().BeTrue();
        request.IsRequestingSwim.Should().BeTrue();
        request.IsRequestingClimb.Should().BeTrue();
        request.CanAffordJump.Should().BeFalse();
        request.IsRequestingControlledDescent.Should().BeFalse();
    }
}
