using System;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Grids;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed class GravitasNavigator3DRestoreLifecycleTests
{
    [Fact]
    public void AcceptedBodyCanLeaveItsTicketAndRetryBlockedOccupancyAtRest()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        using var actor = fixture.CreateActor();
        var world = fixture.Trailblazer.World;
        var navigator = actor.Navigator;
        var destination = navigator.Position + Vector3d.Right;
        Assert.True(world.TryGetGridAndVoxel(destination, out var grid, out var voxel));
        var blocker = world.AllocateObstacleToken();
        Assert.True(grid!.TryAddObstacle(voxel!, blocker));
        int entries = 0;
        navigator.CommittedCellChanged += _ => entries++;
        navigator.AddLocomotionDisplacement(Vector3d.Right);
        fixture.Step(actor);

        Assert.Equal(destination, actor.Body.Position3d);
        Assert.Equal(destination, navigator.Position);
        Assert.Equal(voxel!.Index, navigator.LastCommittedCell!.Value.Address.Index);
        Assert.Empty(GridOccupantManager.GetOccupiedIndices(world, navigator));
        Assert.True(grid!.TryRemoveObstacle(voxel, blocker));
        fixture.Prepare(actor);
        actor.Body.PositionTransform.LocalPosition = destination;
        fixture.Resolve(actor);
        Assert.Equal(destination, navigator.Position);
        Assert.Equal(voxel.WorldIndex, Assert.Single(GridOccupantManager.GetOccupiedIndices(world, navigator)));
        Assert.Equal(1, entries);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void SuccessfulPopulation_ShouldDiscardPreparedMotionBeforeTheNextFrame(bool memoryPack)
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        using GravitasNavigatorActor actor = fixture.CreateActor();
        object body = GravitasRecordSnapshot.Save(actor.Body, memoryPack);
        object navigator = GravitasRecordSnapshot.Save(actor.Navigator, memoryPack);
        Vector3d checkpoint = actor.Navigator.Position;
        actor.Navigator.AddLocomotionDisplacement(Vector3d.Right * Fixed64.Quarter);
        fixture.Prepare(actor);
        fixture.Gravitas.LateSimulate();
        actor.Body.Position3d.Should().NotBe(checkpoint);

        GravitasRecordSnapshot.Load(actor.Body, body);
        GravitasRecordSnapshot.Load(actor.Navigator, navigator);

        Action discardedCommit = actor.Navigator.CommitFrameMotion;
        discardedCommit.Should().Throw<InvalidOperationException>();
        actor.Navigator.Position.Should().Be(checkpoint);
        actor.Navigator.Motor!.TraversalInProgress.Should().BeFalse();
        fixture.Step(actor);
        actor.Navigator.Position.Should().Be(checkpoint);
        actor.Navigator.Position.Should().Be(actor.Body.Position3d);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RejectedPopulation_ShouldPreserveThePreparedMotionAndAllowItsCommit(bool memoryPack)
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false);
        using GravitasNavigatorActor actor = fixture.CreateActor();
        var different = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.Quarter, Fixed64.Half, Fixed64.Quarter),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        object incompatible;
        using (GravitasNavigatorActor other = fixture.CreateActor(profile: different))
            incompatible = GravitasRecordSnapshot.Save(other.Navigator, memoryPack);
        Vector3d checkpoint = actor.Navigator.Position;
        actor.Navigator.AddLocomotionDisplacement(Vector3d.Right * Fixed64.Quarter);
        fixture.Prepare(actor);

        Action load = () => GravitasRecordSnapshot.Load(actor.Navigator, incompatible);
        load.Should().Throw<InvalidOperationException>();
        actor.Navigator.Motor!.TraversalInProgress.Should().BeTrue();
        fixture.Resolve(actor);
        actor.Navigator.Position.Should().Be(checkpoint + Vector3d.Right * Fixed64.Quarter);
        actor.Navigator.Position.Should().Be(actor.Body.Position3d);
    }
}
