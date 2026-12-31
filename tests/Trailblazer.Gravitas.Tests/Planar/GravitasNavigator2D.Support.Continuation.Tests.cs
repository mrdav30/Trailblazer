using System;
using FixedMathSharp;
using Gravitas;
using Gravitas.Queries;
using GridForge.Grids;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed partial class GravitasNavigator2DSupportTests
{
    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void SideView_ReplaysOneSharedCarrierWithAutomaticAndHostOwnedMotion(bool memoryPack)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        var floor = CreateCarrier(physics);
        var riderStart = new Vector2d((Fixed64)(-2), Fixed64.FromFraction(3, 2));
        var hostStart = new Vector2d((Fixed64)2, riderStart.Y);
        using var rider = CreateNavigator(navigation, CreateCapsule(physics, riderStart, Standing), Standing, _ => (19, 1L));
        using var host = CreateHost(navigation, physics, 1);
        rider.RefreshSupport();
        host.RefreshSupport();
        floor.SetPosition(Vector2d.Right);
        var left = new TrekRequest2D(null, false, -Vector2d.Right);
        StepPair(navigation, physics, rider, host, left);
        AssertAcceptedPose(rider, riderStart + Vector2d.Right);
        AssertAcceptedPose(host, hostStart);

        // Populate both bodies first, then bind the new world's carrier lifetime and shared query scratch.
        using var replayWorld = new GridWorld();
        using var replayNavigation = TrailblazerWorldContext.Attach(replayWorld);
        using var replayPhysics = GravitasWorldContext.Attach(replayWorld);
        PublishFloorMap(replayWorld, replayNavigation, replayPhysics);
        var replayFloor = CreateCarrier(replayPhysics);
        replayFloor.SetPosition(floor.Position);
        using var replayRider = CreateNavigator(replayNavigation, CreateCapsule(replayPhysics, riderStart, Standing),
            Standing, _ => (19, 2L));
        using var replayHost = CreateHost(replayNavigation, replayPhysics, 2);
        GravitasRecordSnapshot.Load(replayRider.Body, GravitasRecordSnapshot.Save(rider.Body, memoryPack));
        GravitasRecordSnapshot.Load(replayHost.Body, GravitasRecordSnapshot.Save(host.Body, memoryPack));
        GravitasRecordSnapshot.Load(replayRider, GravitasRecordSnapshot.Save(rider, memoryPack));
        GravitasRecordSnapshot.Load(replayHost, GravitasRecordSnapshot.Save(host, memoryPack));
        var scratch = new PhysicsQueryScratch(128, 16);
        replayRider.ConfigureSupportQueryBudget(SupportBudget, scratch);
        replayHost.ConfigureSupportQueryBudget(SupportBudget, scratch);
        replayRider.RefreshSupport();
        replayHost.RefreshSupport();

        Replay(Vector2d.Zero, Vector2d.Right);
        Replay(Vector2d.Right, -Vector2d.Right);

        GravitasNavigator2D CreateHost(TrailblazerWorldContext context, GravitasWorldContext scene, long lifetime) =>
            new(context, CreateCapsule(scene, hostStart, Standing), MapId,
                new Guid("1615d70a-82ec-49c1-a25a-9240c86fb2c1"), Standing, supportProbeDistance: Fixed64.Quarter,
                carrierIdentity: _ => (19, lifetime), modules: NavigatorModules.Turning);

        void Replay(Vector2d position, Vector2d facing)
        {
            floor.SetPosition(position);
            replayFloor.SetPosition(position);
            var input = new TrekRequest2D(null, false, facing);
            StepPair(navigation, physics, rider, host, input);
            StepPair(replayNavigation, replayPhysics, replayRider, replayHost, input);
            AssertContinuation(rider, replayRider, riderStart + position, facing);
            // Turning alone samples the same floor, but the host has requested no displacement.
            AssertContinuation(host, replayHost, hostStart, facing);
        }
    }

    private static void AssertContinuation(GravitasNavigator2D original, GravitasNavigator2D replay,
        Vector2d expected, Vector2d facing)
    {
        AssertAcceptedPose(original, expected);
        AssertAcceptedPose(replay, expected);
        Assert.Equal(facing, original.Facing);
        Assert.Equal(facing, replay.Facing);
        Assert.Equal(original.Velocity, replay.Velocity);
        Assert.Equal(original.LastCommittedCell!.Value.Address, replay.LastCommittedCell!.Value.Address);
        Assert.True(original.IsGrounded);
        Assert.True(replay.IsGrounded);
        Assert.Equal(1L, original.Support!.Value.Carrier!.Value.Lifetime);
        Assert.Equal(2L, replay.Support!.Value.Carrier!.Value.Lifetime);
        Assert.Null(original.LastSupportQueryExecutionStatus);
        Assert.Equal(PhysicsQueryExecutionStatus.Completed, replay.LastSupportQueryExecutionStatus);
        Assert.Throws<InvalidOperationException>(() => original.LateSimulate());
        Assert.Throws<InvalidOperationException>(() => replay.LateSimulate());
    }
}
