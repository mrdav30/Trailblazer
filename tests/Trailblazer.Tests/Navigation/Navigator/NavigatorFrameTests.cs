using System;
using Trailblazer.Navigation;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed class NavigatorFrameTests
{
    [Fact]
    public void ALookupBelongsToOneLiveWorldAndClockLifetime()
    {
        using var other = TrailblazerWorldContext.CreateOwned();
        Assert.Throws<ArgumentNullException>(() => NavigatorFrame.Capture(null!));
        Assert.False(default(NavigatorFrame).IsCurrent(other));
        NavigatorFrame step;
        var context = TrailblazerWorldContext.CreateOwned();
        using (context)
        {
            step = NavigatorFrame.Capture(context);
            Assert.True(step.IsCurrent(context));
            Assert.False(step.IsCurrent(null));
            Assert.False(step.IsCurrent(other));
            context.Reset();
            Assert.False(step.IsCurrent(context));
            step = NavigatorFrame.Capture(context);
            context.Simulate();
            Assert.False(step.IsCurrent(context));
            step = NavigatorFrame.Capture(context);
            context.LateSimulate();
        }
        Assert.False(step.IsCurrent(context));
    }
}
