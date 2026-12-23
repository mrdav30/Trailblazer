using System;
using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class TrekSpeedTests
{
    [Fact]
    public void SameOrderResolvesAgainstEachSetAtUseTime()
    {
        var guard = new TrekSpeeds(Fixed64.Two, (Fixed64)5, (Fixed64)9);
        var penguin = new TrekSpeeds(Fixed64.One, Fixed64.Two, (Fixed64)3);
        var swimming = new TrekSpeeds((Fixed64)4, (Fixed64)10, (Fixed64)20);
        var escort = TrekSpeed.FromUnitsPerSecond(Fixed64.FromFraction(7, 2));

        Assert.Null(TrekSpeed.Moderate.UnitsPerSecond);
        Assert.Equal(Fixed64.FromFraction(7, 2), escort.UnitsPerSecond);
        Assert.Equal(Fixed64.Two, guard.Resolve(TrekSpeed.Slow));
        Assert.Equal((Fixed64)5, guard.Resolve(TrekSpeed.Moderate));
        Assert.Equal((Fixed64)9, guard.Resolve(TrekSpeed.Fast));
        Assert.Equal(Fixed64.Two, penguin.Resolve(TrekSpeed.Moderate));
        Assert.Equal((Fixed64)10, swimming.Resolve(TrekSpeed.Moderate));
        Assert.Equal(Fixed64.FromFraction(7, 2), guard.Resolve(escort));
        Assert.Equal((Fixed64)3, penguin.Resolve(escort));
        Assert.Equal(Fixed64.FromFraction(7, 2), swimming.Resolve(escort));
        Assert.NotEqual(TrekSpeed.Moderate, TrekSpeed.FromUnitsPerSecond((Fixed64)5));
        Assert.Equal(guard.Fast, guard.Resolve(TrekSpeed.FromUnitsPerSecond(Fixed64.MaxValue)));
    }

    [Fact]
    public void ZeroAndEqualPresetsHaveNoImplicitFallback()
    {
        Assert.Equal(default, TrekSpeed.Stationary);
        Assert.Equal(TrekSpeed.Stationary, TrekSpeed.FromUnitsPerSecond(Fixed64.Zero));
        Assert.Equal(Fixed64.Zero, TrekSpeeds.Default.Resolve(TrekSpeed.Stationary));
        Assert.Equal(Fixed64.Zero, default(TrekSpeeds).Resolve(TrekSpeed.Fast));
        Assert.Equal(default, TrekSpeeds.FromMaximum(Fixed64.Zero));
        Assert.Equal(default, default(TrekSpeeds).ScaleTo(Fixed64.Zero));
        Assert.Equal(default, TrekSpeeds.Default.ScaleTo(Fixed64.Zero));

        var tiny = new TrekSpeeds(default, Fixed64.MinIncrement, Fixed64.MinIncrement);
        Assert.Equal(Fixed64.Zero, tiny.Resolve(TrekSpeed.Slow));
        Assert.Equal(Fixed64.MinIncrement, tiny.Resolve(TrekSpeed.Moderate));
        Assert.Equal(Fixed64.MinIncrement, tiny.Resolve(TrekSpeed.FromUnitsPerSecond(Fixed64.MinIncrement)));
        Assert.Equal(new TrekSpeeds(default, Fixed64.MaxValue, Fixed64.MaxValue), tiny.ScaleTo(Fixed64.MaxValue));
    }

    [Fact]
    public void MaximumPreservesPlanarRoundingAndExplicitScalingUsesTheWholeRatio()
    {
        Assert.Equal(new TrekSpeeds(Fixed64.FromFraction(1, 10), Fixed64.Quarter, Fixed64.Half), TrekSpeeds.Default);
        foreach (var maximum in new[] { Fixed64.MinIncrement, (Fixed64)9, Fixed64.MaxValue })
        {
            var expected = new TrekSpeeds(maximum * Fixed64.FromRaw(858993460), maximum * Fixed64.Half, maximum);
            Assert.Equal(expected, TrekSpeeds.FromMaximum(maximum));
            Assert.Equal(expected, TrekSpeeds.Default.ScaleTo(maximum));
        }

        var guard = new TrekSpeeds(Fixed64.Two, (Fixed64)5, (Fixed64)9);
        Assert.Equal(new TrekSpeeds((Fixed64)4, (Fixed64)10, (Fixed64)18), guard.ScaleTo((Fixed64)18));
        var large = new TrekSpeeds(Fixed64.MinIncrement, Fixed64.MaxValue - Fixed64.One, Fixed64.MaxValue);
        Assert.Equal(large, large.ScaleTo(Fixed64.MaxValue));
    }

    [Fact]
    public void InvalidOrdersAndPresetsAreRejectedAtConstruction()
    {
        Assert.Throws<ArgumentException>(() => TrekSpeed.FromUnitsPerSecond(-Fixed64.MinIncrement));
        Assert.Throws<ArgumentException>(() => new TrekSpeeds(-Fixed64.MinIncrement, default, default));
        Assert.Throws<ArgumentException>(() => new TrekSpeeds(Fixed64.One, default, Fixed64.One));
        Assert.Throws<ArgumentException>(() => new TrekSpeeds(default, Fixed64.Two, Fixed64.One));
        Assert.Throws<ArgumentException>(() => TrekSpeeds.FromMaximum(-Fixed64.One));
        Assert.Throws<ArgumentException>(() => TrekSpeeds.Default.ScaleTo(-Fixed64.One));
        Assert.Throws<ArgumentException>(() => default(TrekSpeeds).ScaleTo(Fixed64.MinIncrement));
    }
}
