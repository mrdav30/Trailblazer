using System;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Query;

public sealed class NavigationProfileContractsTests
{
    [Fact]
    public void KinematicBodyShape_ShouldPreserveExactDimensionsAndValueIdentity()
    {
        var first = new KinematicBodyShape(Fixed64.Zero, (Fixed64)2, Fixed64.Half);
        var same = new KinematicBodyShape(Fixed64.Zero, (Fixed64)2, Fixed64.Half);
        var different = new KinematicBodyShape(Fixed64.Half, (Fixed64)2, Fixed64.Half);

        first.Radius.Should().Be(Fixed64.Zero);
        first.Height.Should().Be((Fixed64)2);
        first.RootToFootOffsetY.Should().Be(Fixed64.Half);
        first.Should().Be(same);
        (first == same).Should().BeTrue();
        first.GetHashCode().Should().Be(same.GetHashCode());
        first.Should().NotBe(different);
        (first != different).Should().BeTrue();
        first.Equals(new KinematicBodyShape(Fixed64.Zero, (Fixed64)3, Fixed64.Half)).Should().BeFalse();
        first.Equals(new KinematicBodyShape(Fixed64.Zero, (Fixed64)2, Fixed64.One)).Should().BeFalse();
        first.Equals((object)"not a shape").Should().BeFalse();
    }

    [Theory]
    [InlineData(-1, 1, 0)]
    [InlineData(0, 0, 0)]
    [InlineData(0, -1, 0)]
    [InlineData(0, 1, -1)]
    public void KinematicBodyShape_ShouldRejectInvalidDimensions(int radius, int height, int offset)
    {
        Action construct = () => _ = new KinematicBodyShape((Fixed64)radius, (Fixed64)height, (Fixed64)offset);

        construct.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void NavigationAgentProfile_ShouldPreserveCompleteExactIdentity()
    {
        KinematicBodyShape shape = new(Fixed64.Half, (Fixed64)2, Fixed64.One);
        var first = new NavigationAgentProfile(
            shape,
            Fixed64.Half,
            Fixed64.One,
            TraversalMedia.Solid | TraversalMedia.Liquid,
            TraversalCapability.Jump | TraversalCapability.Swim);
        var same = new NavigationAgentProfile(
            shape,
            Fixed64.Half,
            Fixed64.One,
            TraversalMedia.Solid | TraversalMedia.Liquid,
            TraversalCapability.Jump | TraversalCapability.Swim);
        var different = new NavigationAgentProfile(
            shape,
            Fixed64.Half,
            Fixed64.One,
            TraversalMedia.Solid | TraversalMedia.Liquid,
            TraversalCapability.Swim);

        first.Shape.Should().Be(shape);
        first.MaxStepUp.Should().Be(Fixed64.Half);
        first.MaxDropDown.Should().Be(Fixed64.One);
        first.AllowedMedia.Should().Be(TraversalMedia.Solid | TraversalMedia.Liquid);
        first.Capabilities.Should().Be(TraversalCapability.Jump | TraversalCapability.Swim);
        first.Should().Be(same);
        first.GetHashCode().Should().Be(same.GetHashCode());
        first.Should().NotBe(different);
        first.Equals((object)"not a profile").Should().BeFalse();

        NavigationAgentProfile[] fieldMutations =
        {
            CreateProfile(new KinematicBodyShape(Fixed64.One, (Fixed64)2, Fixed64.One), Fixed64.Half, Fixed64.One, TraversalMedia.Solid | TraversalMedia.Liquid, TraversalCapability.Jump | TraversalCapability.Swim),
            CreateProfile(shape, Fixed64.One, Fixed64.One, TraversalMedia.Solid | TraversalMedia.Liquid, TraversalCapability.Jump | TraversalCapability.Swim),
            CreateProfile(shape, Fixed64.Half, (Fixed64)2, TraversalMedia.Solid | TraversalMedia.Liquid, TraversalCapability.Jump | TraversalCapability.Swim),
            CreateProfile(shape, Fixed64.Half, Fixed64.One, TraversalMedia.Solid, TraversalCapability.Jump | TraversalCapability.Swim),
            CreateProfile(shape, Fixed64.Half, Fixed64.One, TraversalMedia.Solid | TraversalMedia.Liquid, TraversalCapability.Swim)
        };

        foreach (NavigationAgentProfile mutation in fieldMutations)
            first.Equals(mutation).Should().BeFalse("every profile field is part of exact identity");
    }

    [Fact]
    public void NavigationAgentProfile_ShouldRejectInvalidDimensionsAndUnknownFlagBits()
    {
        KinematicBodyShape shape = new(Fixed64.Half, (Fixed64)2, Fixed64.One);

        Action invalidShape = () => _ = CreateProfile(default);
        Action negativeStep = () => _ = CreateProfile(shape, maxStepUp: -Fixed64.One);
        Action negativeDrop = () => _ = CreateProfile(shape, maxDropDown: -Fixed64.One);
        Action unknownMedia = () => _ = CreateProfile(shape, allowedMedia: (TraversalMedia)(1 << 10));
        Action unknownCapability = () => _ = CreateProfile(shape, capabilities: (TraversalCapability)(1 << 5));

        invalidShape.Should().Throw<ArgumentException>();
        negativeStep.Should().Throw<ArgumentOutOfRangeException>();
        negativeDrop.Should().Throw<ArgumentOutOfRangeException>();
        unknownMedia.Should().Throw<ArgumentOutOfRangeException>();
        unknownCapability.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(TraversalCapability.None)]
    [InlineData(TraversalCapability.Jump)]
    [InlineData(TraversalCapability.Climb)]
    [InlineData(TraversalCapability.Swim)]
    [InlineData(TraversalCapability.Fly)]
    [InlineData(TraversalCapability.Teleport)]
    [InlineData(TraversalCapability.Jump | TraversalCapability.Climb | TraversalCapability.Swim
        | TraversalCapability.Fly | TraversalCapability.Teleport)]
    public void NavigationAgentProfile_ShouldAcceptKnownCapabilityBits(TraversalCapability capabilities)
    {
        KinematicBodyShape shape = new(Fixed64.Half, (Fixed64)2, Fixed64.One);

        CreateProfile(shape, capabilities: capabilities).Capabilities.Should().Be(capabilities);
    }

    [Fact]
    public void CompositeDeclarationCannotIntroduceAnUnnamedCapability()
    {
        const TraversalCapability unnamed = (TraversalCapability)(1 << 12);
        var declarations = new[]
        {
            TraversalCapability.None,
            TraversalCapability.Jump,
            TraversalCapability.Jump | unnamed,
            TraversalCapability.Climb
        };

        Assert.Equal(TraversalCapability.Jump | TraversalCapability.Climb,
            TraversalCapabilityMask.GetKnown(declarations));
    }

    [Fact]
    public void NavigationAgentProfile_ShouldAcceptEveryDeclaredCapabilityBit()
    {
        KinematicBodyShape shape = new(Fixed64.Half, (Fixed64)2, Fixed64.One);
        foreach (TraversalCapability capability in Enum.GetValues(typeof(TraversalCapability)))
        {
            int bit = (int)capability;
            if (bit == 0 || (bit & unchecked(bit - 1)) != 0)
                continue;

            CreateProfile(shape, capabilities: capability).Capabilities.Should().Be(capability);
        }
    }

    [Theory]
    [InlineData(1 << 5)]
    [InlineData((1 << 5) | (int)TraversalCapability.Jump)]
    [InlineData(1 << 10)]
    [InlineData(int.MinValue)]
    [InlineData(int.MinValue | (int)TraversalCapability.Teleport)]
    public void NavigationAgentProfile_ShouldRejectUnknownCapabilityBitsEvenWhenKnownBitsArePresent(int bits)
    {
        KinematicBodyShape shape = new(Fixed64.Half, (Fixed64)2, Fixed64.One);
        var capabilities = (TraversalCapability)bits;
        Action construct = () => _ = CreateProfile(shape, capabilities: capabilities);

        construct.Should().Throw<ArgumentOutOfRangeException>().Which.ParamName.Should().Be("capabilities");
    }

    private static NavigationAgentProfile CreateProfile(
        KinematicBodyShape shape,
        Fixed64 maxStepUp = default,
        Fixed64 maxDropDown = default,
        TraversalMedia allowedMedia = TraversalMedia.Solid,
        TraversalCapability capabilities = TraversalCapability.None) =>
        new(shape, maxStepUp, maxDropDown, allowedMedia, capabilities);
}
