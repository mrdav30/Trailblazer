using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DTests
{
    [Fact]
    public void ActorReservationSpansModesAndSurvivesUntilTheOwningLifetimeEnds()
    {
        using var world = CreateScene(false);
        using var plane = new Host(world, default, Fixed64.Quarter, modules: NavigatorModules.Turning);
        var walker = new TestNavigator(world);
        void Setup() => walker.Setup(default, PathTestFactory.DefaultNavigationProfile, globalId: plane.GlobalId);
        Assert.Throws<InvalidOperationException>(Setup);
        plane.Dispose();
        Setup();
        plane.Dispose();
        Assert.Throws<InvalidOperationException>(() => new Host(world, default, Fixed64.Quarter));
        walker.Reset();
        using var next = new Host(world, default, Fixed64.Quarter);
        Assert.Equal(plane.GlobalId, next.GlobalId);
        walker.BindContext(world);
        Assert.Throws<InvalidOperationException>(() => walker.Initialize(new TrekCondition()));
        walker.Reset();
        Assert.Throws<InvalidOperationException>(() => new Host(world, default, Fixed64.Quarter));
    }

    [Fact]
    public void FailedHostCleanupStillReleasesTicketAndIdentity()
    {
        using var world = CreateScene(false);
        var actor = new Host(world, default, Fixed64.Quarter);
        world.Simulate();
        actor.Simulate();
        actor.LateSimulate();
        world.LateSimulate();
        actor.OnClearSupport = () => throw new ArgumentException();
        Assert.Throws<ArgumentException>(actor.Dispose);
        actor.Dispose();
        using var replacement = new Host(world, default, Fixed64.Quarter);
        world.Simulate();
        replacement.Simulate();
        replacement.LateSimulate();
        world.LateSimulate();
        Assert.NotNull(replacement.LastCommittedCell);
        Assert.Equal(actor.GlobalId, replacement.GlobalId);
    }

    [Fact]
    public void GenerationSkipsExplicitActorAcrossModesAndRegistrationRollsBackOnHookFailure()
    {
        using var world = CreateScene(false);
        using var other = CreateScene(false);
        using var plane = new Host(other, default, Fixed64.Quarter);
        var state = new NavigationMotionResult2D(plane.Pose, NavigationSupportStatus.NotApplicable);
        NavSteering2D Create(TrailblazerWorldContext context, Guid? id) =>
            new(context, "plane", id, state, plane.NavigationProfile);

        using var first = Create(other, null);
        Assert.NotEqual(Guid.Empty, first.GlobalId);
        using var explicitActor = Create(world, first.GlobalId);
        var walker = new TestNavigator(world);
        walker.Setup(default, PathTestFactory.DefaultNavigationProfile);
        Assert.NotEqual(first.GlobalId, walker.GlobalId);
        Assert.Throws<InvalidOperationException>(() => Create(world, walker.GlobalId));
        walker.Reset();

        using (world.RegisterOnReset($"Navigator2D:{plane.GlobalId:N}", 0, () => { }))
            Assert.Throws<InvalidOperationException>(() => Create(world, plane.GlobalId));
        using var retry = Create(world, plane.GlobalId);
        Assert.Equal(plane.GlobalId, retry.GlobalId);
    }
}
