using FixedMathSharp;
using Trailblazer.Navigation;
using Xunit;

namespace Trailblazer.Tests.Navigation.Steering;

/// <summary>Compares resolved host travel with the complete requested segment.</summary>
public sealed class MotionAcceptanceTests
{
    [Fact]
    public void SpatialClipRequiresTheSameProgressOnEveryAxis()
    {
        Vector3d end = new(2, 4, 6);
        Assert.Equal(NavigationStepOutcome.Clipped, MotionAcceptance.Classify(default, end, new(1, 2, 3)));
        Assert.Equal(NavigationStepOutcome.Deflected, MotionAcceptance.Classify(default, end, new(1, 2, 4)));
        Assert.Equal(NavigationStepOutcome.Deflected, MotionAcceptance.Classify(default, end, new(1, 3, 3)));
        Assert.Equal(NavigationStepOutcome.Deflected, MotionAcceptance.Classify(default, end, new(3, 6, 9)));
        Assert.Equal(NavigationStepOutcome.Deflected, MotionAcceptance.Classify(default, end, -end));
        Assert.Equal(NavigationStepOutcome.Deflected, MotionAcceptance.Classify(end, end, Vector3d.Zero));
    }

    [Fact]
    public void ConstantXRejectsSidewaysDriftAndAcceptsExactVerticalTravel()
    {
        Vector3d start = new(Fixed64.One, Fixed64.MinValue, Fixed64.Two);
        Vector3d end = new(Fixed64.One, Fixed64.MaxValue, Fixed64.Two);
        Assert.Equal(NavigationStepOutcome.Clipped, MotionAcceptance.Classify(start, end, new(1, 0, 2)));
        Assert.Equal(NavigationStepOutcome.Deflected, MotionAcceptance.Classify(start, end, new(2, 0, 2)));
        Assert.Equal(NavigationStepOutcome.Deflected, MotionAcceptance.Classify(start, end, new(1, 0, 3)));
    }

    [Fact]
    public void AStationaryRequestCanBeAcceptedOrDisplaced()
    {
        var origin = Vector2d.Right;
        Assert.Equal(NavigationStepOutcome.Accepted, MotionAcceptance.Classify(origin, origin, origin));
        Assert.Equal(NavigationStepOutcome.Deflected, MotionAcceptance.Classify(origin, origin, Vector2d.Zero));
        Assert.Equal(NavigationStepOutcome.Blocked, MotionAcceptance.Classify(origin, Vector2d.Zero, origin));
        Assert.Equal(NavigationStepOutcome.Clipped, MotionAcceptance.Classify(origin, Vector2d.Zero, origin * Fixed64.Half));
    }
}
