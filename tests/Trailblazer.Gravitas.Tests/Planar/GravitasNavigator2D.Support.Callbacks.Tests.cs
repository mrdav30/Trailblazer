using System;
using FixedMathSharp;
using Gravitas;
using Gravitas.Colliders;
using Gravitas.Materials;
using Gravitas.Queries;
using Gravitas.Support;
using GridForge.Grids;
using Trailblazer.Navigation;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed partial class GravitasNavigator2DSupportTests
{
    public enum CarrierChange { Registration, Pose, Shape, Material }

    [Fact]
    public void WaterLookup_RejectsMatchingRateChangesAfterResolution()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        var start = Vector2d.Forward * Fixed64.FromFraction(3, 2);
        int changedRate = physics.FrameRate * 2;
        using var actor = new GravitasNavigator2D(navigation, CreateCapsule(physics, start, Standing), MapId,
            new Guid("7f054cfd-f3ee-4036-9c12-4a5aba298d56"), Standing, supportProbeDistance: Fixed64.Quarter,
            waterContact: _ =>
            {
                physics.SetFrameRate(changedRate);
                navigation.SetFrameRate(changedRate);
                return null;
            }, modules: NavigatorModules.Turning);
        navigation.Simulate();
        physics.Simulate();
        actor.Simulate();
        physics.LateSimulate();
        Assert.Throws<InvalidOperationException>(actor.LateSimulate);
        Assert.Equal(changedRate, navigation.FrameRate);
        Assert.False(actor.HasPreparedFrame);
        Assert.Null(actor.Support);
        navigation.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WaterLookup_RejectsChangesToTheSourceEvenWhenItsPoseIsUnchanged(bool changeMobility)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddBox(physics, default, new Vector2d(9, 1));
        var start = Vector2d.Forward * Fixed64.FromFraction(3, 2);
        var body = CreateCapsule(physics, start, Standing);
        using var rider = new GravitasNavigator2D(navigation, body, MapId,
            new Guid("1520ace6-902a-47ca-81d9-6cf123c37388"), Standing, supportProbeDistance: Fixed64.Quarter,
            waterContact: _ =>
            {
                if (changeMobility)
                    body.SetMotionType(PhysicsMobilityType.Dynamic);
                else
                    body.Collider.Material = PhysicsMaterial.Default;
                return null;
            }, modules: NavigatorModules.Turning);
        navigation.Simulate();
        physics.Simulate();
        rider.Simulate();
        physics.LateSimulate();
        Assert.Throws<InvalidOperationException>(() => rider.LateSimulate());
        Assert.Equal(changeMobility ? PhysicsMobilityType.Dynamic : PhysicsMobilityType.Kinematic, body.MotionType);
        Assert.False(rider.HasPreparedFrame);
        Assert.Null(rider.Support);
        AssertAcceptedPose(rider, start);
        navigation.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CarrierLookup_AnIneligiblePlatformStopsCarryingBeforeTheNextProbe(bool excludedLayer)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        var floor = AddBox(physics, default, new Vector2d(9, 1));
        var start = Vector2d.Forward * Fixed64.FromFraction(3, 2);
        int lookups = 0;
        using var rider = new GravitasNavigator2D(navigation, CreateCapsule(physics, start, Standing), MapId,
            new Guid("28e836b5-17ab-4f00-9f67-4f39649380cc"), Standing, NavigationMotorSettings2D.SideView((Fixed64)16),
            supportLayers: PhysicsLayerMask.FromLayer(floor.Layer), supportProbeDistance: Fixed64.Quarter,
            carrierIdentity: _ => { lookups++; return (19, 1L); });
        rider.RefreshSupport();
        Assert.True(rider.IsGrounded);
        if (excludedLayer)
            floor.Layer = new PhysicsLayer(1);
        else
            floor.IsTrigger = true;
        MovePlatform(floor);
        AdvanceRider(navigation, physics, rider);
        Assert.Equal(1, lookups);
        Assert.Equal(start.X, rider.Pose.Center.X);
        Assert.Equal(NavigationSupportStatus.NoSupport, rider.SupportStatus);
        Assert.Null(rider.Support);
    }

    [Fact]
    public void CarrierLookup_AChangedStableIdCannotReuseTheOldAnchorAtTheSameLifetime()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        var floor = CreateCarrier(physics);
        var start = Vector2d.Forward * Fixed64.FromFraction(3, 2);
        int owner = 19;
        using var rider = CreateNavigator(navigation, CreateCapsule(physics, start, Standing), Standing, _ => (owner, 1L));
        rider.RefreshSupport();
        owner++;
        floor.SetPosition(Vector2d.Right);
        AdvanceRider(navigation, physics, rider);
        AssertAcceptedPose(rider, start);
        Assert.Equal(owner, rider.Support!.Value.Carrier!.Value.StableId);
        floor.SetPosition(Vector2d.Zero);
        AdvanceRider(navigation, physics, rider);
        AssertAcceptedPose(rider, start - Vector2d.Right);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CarrierLookup_RejectedRefreshPreservesThePreviousBindingWhenEitherWorldAdvances(bool advancePhysics)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        var floor = CreateCarrier(physics);
        var start = Vector2d.Forward * Fixed64.FromFraction(3, 2);
        bool advance = false;
        using var rider = CreateNavigator(navigation, CreateCapsule(physics, start, Standing), Standing, _ =>
        {
            if (!advance)
                return (19, 1L);
            advance = false;
            if (advancePhysics)
                physics.Simulate();
            else
                navigation.Simulate();
            return null;
        });
        rider.RefreshSupport();
        var previous = rider.Support;
        advance = true;
        Assert.Throws<InvalidOperationException>(() => rider.RefreshSupport());
        Assert.Equal(previous, rider.Support);
        if (advancePhysics)
            physics.LateSimulate();
        else
            navigation.LateSimulate();

        // A rejected null identity must not detach the last accepted platform.
        floor.SetPosition(Vector2d.Right);
        AdvanceRider(navigation, physics, rider);
        AssertAcceptedPose(rider, start + Vector2d.Right);
    }

    [Theory]
    [InlineData(false, CarrierChange.Registration)]
    [InlineData(false, CarrierChange.Pose)]
    [InlineData(false, CarrierChange.Material)]
    [InlineData(true, CarrierChange.Registration)]
    [InlineData(true, CarrierChange.Pose)]
    [InlineData(true, CarrierChange.Shape)]
    public void CarrierLookup_RejectsChangedWitnessBeforePublishingContact(bool commit, CarrierChange change)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        var floor = CreateCarrier(physics);
        var start = Vector2d.Forward * Fixed64.FromFraction(3, 2);
        bool mutate = false;
        bool changed = false;
        using var rider = CreateNavigator(navigation, CreateCapsule(physics, start, Standing), Standing, Resolve);
        if (change is CarrierChange.Registration or CarrierChange.Material)
            rider.ConfigureSupportQueryBudget(SupportBudget, new PhysicsQueryScratch(128, 16));
        rider.RefreshSupport();
        AdvanceRider(navigation, physics, rider);
        var previous = rider.Support;
        var cell = rider.LastCommittedCell;
        var occupied = Assert.Single(GridOccupantManager.GetOccupiedIndices(world, rider));
        int entries = 0;
        rider.CommittedCellChanged += _ => entries++;
        if (commit)
        {
            navigation.Simulate();
            physics.Simulate();
            rider.Simulate();
            physics.LateSimulate();
        }

        mutate = true;
        if (commit)
            Assert.Throws<InvalidOperationException>(() => rider.LateSimulate());
        else
            Assert.Throws<InvalidOperationException>(() => rider.RefreshSupport());
        Assert.True(changed);
        Assert.False(rider.HasPreparedFrame);
        Assert.Equal(previous, rider.Support);
        Assert.Equal(cell, rider.LastCommittedCell);
        Assert.Equal(occupied, Assert.Single(GridOccupantManager.GetOccupiedIndices(world, rider)));
        Assert.Equal(0, entries);
        AssertAcceptedPose(rider, start);
        if (commit)
        {
            rider.AbortFrameMotion();
            navigation.LateSimulate();
        }

        // The new sample owns the next carry. Retry without replaying a stale offset.
        rider.RefreshSupport();
        Assert.Equal(-floor.Position.X, rider.Support!.Value.Carrier!.Value.LocalAnchor.X);
        Assert.Equal(floor.Collider.Material.DynamicFriction, rider.Support.Value.Friction);
        floor.SetPosition(floor.Position + Vector2d.Right);
        AdvanceRider(navigation, physics, rider);
        AssertAcceptedPose(rider, start + Vector2d.Right);
        Assert.NotEqual(occupied, Assert.Single(GridOccupantManager.GetOccupiedIndices(world, rider)));
        Assert.Equal(1, entries);
        Assert.Throws<InvalidOperationException>(() => rider.LateSimulate());
        Assert.Equal(1, entries);

        (int, long)? Resolve(LSCollider2D owner)
        {
            Assert.Same(floor.Collider, owner);
            if (mutate)
            {
                mutate = false;
                ChangeCarrier(floor, change);
                changed = true;
            }
            return (19, 1L);
        }
    }

    [Theory]
    [InlineData(CarrierChange.Registration)]
    [InlineData(CarrierChange.Pose)]
    public void CarrierLookup_RejectsChangesWhilePreparingCarryBeforeSubmittingMotion(CarrierChange change)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        // A bodyless platform can move during prepare. Static body edits are prohibited mid-step.
        var floor = AddBox(physics, default, new Vector2d(9, 1));
        var start = Vector2d.Forward * Fixed64.FromFraction(3, 2);
        bool mutate = false;
        using var rider = CreateNavigator(navigation, CreateCapsule(physics, start, Standing), Standing, _ =>
        {
            if (mutate)
            {
                if (change == CarrierChange.Registration)
                {
                    var agent = floor.Agent;
                    floor.Deactivate();
                    floor.InitializeWithNoBody(agent);
                }
                else
                    MovePlatform(floor);
                mutate = false;
            }
            return (19, 1L);
        });
        rider.RefreshSupport();
        var previous = rider.Support;
        navigation.Simulate();
        physics.Simulate();
        mutate = true;
        Assert.Throws<InvalidOperationException>(() => rider.Simulate());
        Assert.False(mutate);
        Assert.False(rider.HasPreparedFrame);
        Assert.Equal(previous, rider.Support);
        AssertAcceptedPose(rider, start);
        physics.LateSimulate();
        navigation.LateSimulate();

        // A recycled owner has no claim on the previous anchor, even with the same host ID.
        MovePlatform(floor);
        AdvanceRider(navigation, physics, rider);
        AssertAcceptedPose(rider, change == CarrierChange.Registration ? start : start + Vector2d.Right);
    }

    private static void MovePlatform(LSAABBoxCollider2D floor)
    {
        Assert.True(floor.Agent.Transform.TrySetWorldPosition(new Vector3d(Fixed64.One, HostY, Fixed64.Zero)));
        floor.Simulate();
        Assert.Equal(Vector2d.Right, floor.Center);
    }

    private static SolidBody2D CreateCarrier(GravitasWorldContext physics)
    {
        var floor = new SolidBody2D(CreateAgent(physics, Vector2d.Zero), new LSAABBoxCollider2D(new Vector2d(9, 1)));
        floor.Initialize(Vector2d.Zero, motionType: PhysicsMobilityType.Static);
        return floor;
    }

    private static void ChangeCarrier(SolidBody2D floor, CarrierChange change)
    {
        switch (change)
        {
            case CarrierChange.Registration:
                floor.Deactivate();
                floor.Initialize(Vector2d.Zero, motionType: PhysicsMobilityType.Static);
                break;
            case CarrierChange.Pose:
                floor.SetPosition(Vector2d.Right);
                break;
            case CarrierChange.Shape:
                ((LSAABBoxCollider2D)floor.Collider).Size += Vector2d.Right;
                floor.Collider.Simulate();
                break;
            case CarrierChange.Material:
                floor.Collider.Material = PhysicsMaterial.Frictionless;
                break;
        }
    }
}
