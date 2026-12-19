using System;
using System.Collections.Generic;
using FixedMathSharp;
using FluentAssertions;
using Gravitas;
using Gravitas.Colliders;
using Gravitas.Materials;
using Gravitas.Queries;
using Gravitas.Support;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;
using static Trailblazer.Gravitas.Tests.Support.GravitasPlanarPhysicsFixture;

namespace Trailblazer.Gravitas.Tests;

public sealed partial class GravitasNavigator2DSupportTests
{
    private const string MapId = "side-view-floor";
    private static readonly Fixed64 HostY = (Fixed64)7;
    private static readonly NavigationAgentProfile2D Standing = CreateProfile(Fixed64.One);
    private static readonly NavigationAgentProfile2D Compact = CreateProfile(Fixed64.Zero);
    private static readonly PhysicsQueryBudget SupportBudget = new(4096, 4096, 4096);

    [Fact]
    public void SideViewFlight_CommitsIndependentCeilingClipsHoverAndLandingsInOneBatch()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddBox(physics, Vector2d.Zero, new Vector2d(9, 1));
        AddBox(physics, new Vector2d(Fixed64.Two, Fixed64.FromFraction(7, 2)), new Vector2d(1, 1));
        var body = new NavigationAgentProfile2D(Standing.Mode, Standing.Radius, Standing.AxisLength,
            default, default, Standing.MinimumSupportNormalDot, TraversalMedia.Solid, TraversalCapability.Fly);
        var tuning = new LocomotionProfile2D(NavigationMotorSettings2D.SideView(default))
            .WithFly(new FlyLocomotion2D((Fixed64)4, (Fixed64)256, (Fixed64)16, (Fixed64)8));
        var floor = Fixed64.FromFraction(3, 2);
        using var free = Create(-Fixed64.Two, new Guid("aa30c518-5509-4915-a46f-92fe2159bb1e"));
        using var clipped = Create(Fixed64.Two, new Guid("58432a26-ef52-4fc8-8ea8-a35d89d4c094"));

        // The right capsule has only half a unit of headroom. Hover at the two accepted heights.
        Step(default(TrekRequest2D).WithFlight(Vector2d.Forward, true));
        free.Velocity.Should().Be(Vector2d.Forward * (Fixed64)16);
        clipped.Velocity.Should().Be(Vector2d.Forward * (Fixed64)8);
        Step(default(TrekRequest2D).WithFlight(Vector2d.Zero, true));
        AssertAcceptedPose(free, new Vector2d(-Fixed64.Two, floor + Fixed64.One));
        AssertAcceptedPose(clipped, new Vector2d(2, 2));
        clipped.Motor.Handler.Fly!.IsFlying.Should().BeTrue();
        clipped.Velocity.Should().Be(Vector2d.Zero);

        Step(default(TrekRequest2D).WithFlight(Vector2d.Forward, null));
        clipped.Motor.Handler.Fly.IsFlying.Should().BeFalse();
        clipped.Velocity.Should().Be(-Vector2d.Forward);
        var descend = default(TrekRequest2D).WithFlight(-Vector2d.Forward, true);
        Step(descend);
        AssertAcceptedPose(clipped, new Vector2d(Fixed64.Two, floor));
        clipped.IsGrounded.Should().BeTrue();
        clipped.Motor.Handler.Fly.IsFlying.Should().BeFalse();
        free.Velocity.Should().Be(-Vector2d.Forward * (Fixed64)8);
        free.Motor.Handler.Fly!.IsFlying.Should().BeTrue();
        Step(descend);
        AssertAcceptedPose(free, new Vector2d(-Fixed64.Two, floor));
        free.IsGrounded.Should().BeTrue();
        free.Motor.Handler.Fly.IsFlying.Should().BeFalse();

        GravitasNavigator2D Create(Fixed64 x, Guid id)
        {
            var capsule = CreateCapsule(physics, new Vector2d(x, floor), body);
            var actor = new GravitasNavigator2D(tuning.CreateForActor(), navigation, capsule, MapId, id, body,
                supportProbeDistance: Fixed64.FromFraction(1, 64));
            actor.RefreshSupport();
            return actor;
        }

        void Step(TrekRequest2D input) => StepPair(navigation, physics, free, clipped, input);
    }

    [Fact]
    public void RisingWaterPublishesTheSameHistoryThroughTheAdapterAndStandaloneMotor()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddBox(physics, Vector2d.Zero, new Vector2d(9, 1));
        var center = new Vector2d(default, Fixed64.FromFraction(3, 2));
        var water = NavigationWaterContact2D.Dry;
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.SideView(default)).WithWater();
        using var actor = new GravitasNavigator2D(profile, navigation, CreateCapsule(physics, center, Standing),
            MapId, new Guid("43324722-d06d-4622-b70f-952f8ffa1000"), Standing, supportProbeDistance: Fixed64.Quarter,
            waterContact: _ => water);
        actor.RefreshSupport();
        var state = actor.Motor.CurrentState;
        Assert.True(state.IsGrounded);
        Assert.Null(state.PreviousState);
        var standalone = new NavMotor2D(navigation, NavigationMode2D.SideView,
            new NavigationMotionResult2D(actor.Pose, state.ToTrekCondition()),
            profile.CreateForActor(), Standing.Capabilities, Standing.MinimumSupportNormalDot);

        Step(NavigationWaterContact2D.SideView(center.Y));
        Assert.Equal(TraversalMedium.Liquid, state.Medium);
        Assert.Equal(TraversalMedium.Solid, state.PreviousMedium);
        Assert.True(state.WasGrounded);
        Assert.False(state.IsGrounded);
        Assert.False(state.IsSubmerged);
        Assert.True(actor.Motor.StateChanged);
        actor.RefreshSupport();
        Assert.True(state.WasGrounded);
        Assert.Equal(TraversalMedium.Solid, state.PreviousMedium);
        Step(NavigationWaterContact2D.SideView(center.Y + Fixed64.One));
        Assert.True(state.IsSubmerged);
        Assert.False(state.WasSubmerged);
        Assert.False(actor.Motor.StateChanged);
        Step(NavigationWaterContact2D.Dry);
        Assert.True(state.WasSubmerged);
        Assert.True(state.IsGrounded);
        Assert.Equal(TraversalMedium.Solid, state.Medium);

        void Step(NavigationWaterContact2D sample)
        {
            var before = state.ToTrekCondition();
            water = sample;
            navigation.Simulate();
            physics.Simulate();
            standalone.PrepareFrameMotion(default);
            actor.PrepareFrameMotion();
            physics.LateSimulate();
            Assert.Equal(before, state.ToTrekCondition());
            actor.CommitFrameMotion();
            Assert.Equal(NavigationSupportStatus.Found, state.SupportStatus);
            Assert.Equal(before, state.PreviousState);
            standalone.CommitFrameMotion(new NavigationMotionResult2D(actor.Pose, actor.SupportStatus, actor.Support, sample));
            navigation.LateSimulate();
            Assert.Equal(state.ToTrekCondition(), standalone.CurrentState.ToTrekCondition());
            Assert.Equal(state.PreviousState, standalone.CurrentState.PreviousState);
            Assert.Equal(state.IsGrounded, standalone.IsGrounded);
            Assert.Equal(state.IsSubmerged, standalone.CurrentState.IsSubmerged);
        }
    }

    [Fact]
    public void SideViewSwim_OnlyTheUnobstructedSwimmerLeavesWaterAfterOneSharedResolve()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddBox(physics, Vector2d.Zero, new Vector2d(9, 1));
        AddBox(physics, new Vector2d(Fixed64.Two, Fixed64.FromFraction(7, 2)), new Vector2d(1, 1));
        var body = new NavigationAgentProfile2D(Standing.Mode, Standing.Radius, Standing.AxisLength,
            default, default, Standing.MinimumSupportNormalDot, TraversalMedia.Solid, TraversalCapability.Swim);
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.SideView(default))
            .WithWater(new WaterLocomotion2D((Fixed64)16, (Fixed64)256, waterDragFactor: Fixed64.Zero));
        var surface = Fixed64.FromFraction(9, 4);
        using var free = Create(-Fixed64.Two, new Guid("c95b7407-892e-4fbd-9bce-aab443c619ae"));
        using var clipped = Create(Fixed64.Two, new Guid("8d58b3d9-bb68-43c5-8333-e660b12325cb"));

        StepPair(navigation, physics, free, clipped, default(TrekRequest2D).WithSwim(Vector2d.Forward));
        AssertAcceptedPose(free, new Vector2d(-Fixed64.Two, Fixed64.FromFraction(5, 2)));
        AssertAcceptedPose(clipped, new Vector2d(2, 2));
        free.Motor.Handler.Water!.IsInLiquid.Should().BeFalse();
        var swimmer = clipped.Motor.Handler.Water!;
        swimmer.IsSwimming.Should().BeTrue();
        swimmer.IsDiving.Should().BeTrue();
        swimmer.FrameVelocity.Should().Be(Vector2d.Forward * (Fixed64)8);
        swimmer.UnderwaterTimer.Should().Be(navigation.DeltaTime);

        GravitasNavigator2D Create(Fixed64 x, Guid id)
        {
            var capsule = CreateCapsule(physics, new Vector2d(x, Fixed64.FromFraction(3, 2)), body);
            var actor = new GravitasNavigator2D(profile.CreateForActor(), navigation, capsule, MapId, id, body,
                supportProbeDistance: Fixed64.FromFraction(1, 64), waterContact: pose => pose.Center.Y > surface
                    ? NavigationWaterContact2D.Dry : NavigationWaterContact2D.SideView(surface));
            actor.RefreshSupport();
            return actor;
        }
    }

    [Fact]
    public void MantleClearanceIsRenewedOncePerActorBeforeSubmittingTheNextStep()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddBox(physics, Vector2d.Zero, new Vector2d(9, 1));
        var body = new NavigationAgentProfile2D(Standing.Mode, Standing.Radius, Standing.AxisLength,
            default, default, Standing.MinimumSupportNormalDot, TraversalMedia.Solid, TraversalCapability.Climb);
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.SideView(default))
            .WithClimb(new ClimbLocomotion2D((Fixed64)8, (Fixed64)128, validateActiveMantleWithHost: true));
        using var free = Create(-Fixed64.Two, new Guid("a5516b0d-b6e6-4a36-ae5c-c0e807b95fca"), out var left);
        using var blocked = Create(Fixed64.One, new Guid("3c7b225a-92c2-498d-b2ee-f2282bb5e69a"), out var right);
        int slips = 0;
        blocked.Motor.Events.OnClimbSlip = () => slips++;
        var input = default(TrekRequest2D).WithClimb(Fixed64.One);
        StepPair(navigation, physics, free, blocked, input);
        StepPair(navigation, physics, free, blocked, input);
        Assert.True(free.Motor.Handler.Climb!.IsMantling);
        Assert.True(blocked.Motor.Handler.Climb!.IsMantling);
        var halfway = right.Exit - Vector2d.Right * Fixed64.Half;
        AssertAcceptedPose(blocked, halfway);

        // A new obstruction intersects the right destination but leaves the current body clear.
        var obstacle = new LSAABBoxCollider2D(new Vector2d(Fixed64.Quarter, Fixed64.One)) { Layer = new PhysicsLayer(1) };
        obstacle.InitializeWithNoBody(CreateAgent(physics, right.Exit + Vector2d.Right * Fixed64.Quarter));
        StepPair(navigation, physics, free, blocked, input);
        AssertAcceptedPose(free, left.Exit);
        AssertAcceptedPose(blocked, halfway);
        Assert.True(free.IsGrounded);
        Assert.False(free.Motor.Handler.Climb.IsClimbing);
        Assert.False(blocked.Motor.Handler.Climb.IsClimbing);
        Assert.Equal(1, slips);
        Assert.Equal((3, 2, 2), (left.Samples, left.Queries, left.Validations));
        Assert.Equal((3, 2, 2), (right.Samples, right.Queries, right.Validations));

        GravitasNavigator2D Create(Fixed64 x, Guid id, out ClearanceProbe probe)
        {
            var center = new Vector2d(x, Fixed64.FromFraction(3, 2));
            var capsule = CreateCapsule(physics, center, body);
            var actor = new GravitasNavigator2D(profile.CreateForActor(), navigation, capsule, MapId, id, body,
                supportProbeDistance: Fixed64.FromFraction(1, 64));
            actor.RefreshSupport();
            probe = new ClearanceProbe(physics, actor.Motor, center);
            actor.Motor.Handler.Climb!.ClimbResolver = probe;
            return actor;
        }
    }

    private sealed class ClearanceProbe(GravitasWorldContext physics, NavMotor2D motor, Vector2d top)
        : IClimbAffordanceResolver2D, IActiveMantleValidator2D
    {
        public Vector2d Exit => top + Vector2d.Right;
        public int Samples, Queries, Validations;
        private bool _blocked;

        public bool TryResolveClimbAffordance(NavigationPose2D pose, out ClimbAffordanceSnapshot2D snapshot)
        {
            Samples++;
            bool held = motor.Handler.Climb!.IsClimbing;
            if (held)
            {
                // Check the standing capsule's exit envelope once, excluding floor and actor layers.
                Queries++;
                _blocked = physics.Query2D.OverlapAabb(Exit, new Vector2d(1, 2), PhysicsLayerMask.FromLayer(1), out _);
            }
            snapshot = new(ClimbAffordanceKind.Ledge, 7, 1, top - Vector2d.Forward, top,
                mantleTargetPosition: held ? Exit : null);
            return true;
        }

        public bool TryValidateActiveMantle(TransitState2D currentState, ActiveMantleState2D activeMantle,
            out MantleValidationSnapshot snapshot)
        {
            Assert.Same(motor.CurrentState, currentState);
            Assert.Equal(Exit, activeMantle.MantleTargetPosition);
            Validations++;
            snapshot = _blocked ? MantleValidationSnapshot.Cancel : MantleValidationSnapshot.Continue;
            return true;
        }
    }

    private static void StepPair(TrailblazerWorldContext navigation, GravitasWorldContext physics,
        GravitasNavigator2D free, GravitasNavigator2D clipped, TrekRequest2D input)
    {
        navigation.Simulate();
        physics.Simulate();
        free.PrepareFrameMotion(input);
        clipped.PrepareFrameMotion(input);
        physics.LateSimulate();
        free.CommitFrameMotion();
        clipped.CommitFrameMotion();
        navigation.LateSimulate();
    }

    [Theory]
    [InlineData(8)]
    [InlineData(3)]
    [InlineData(0)]
    public void SideView_ControlledDescentAndFreeFallCommitThroughOneResolve(int controlEighths)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddBox(physics, Vector2d.Zero, new Vector2d(9, 1));
        var settings = NavigationMotorSettings2D.SideView((Fixed64)8);
        var profile = new LocomotionProfile2D(settings)
            .WithControlledDescent(Fixed64.One, (Fixed64)4, Fixed64.FromFraction(controlEighths, 8));
        var startHeight = Fixed64.FromFraction(5, 2);
        var probeDistance = Fixed64.FromFraction(1, 64);
        var left = new Vector2d(-Fixed64.Two, startHeight);
        var right = new Vector2d(Fixed64.Two, startHeight);
        using var controlled = new GravitasNavigator2D(profile, navigation, CreateCapsule(physics, left, Standing),
            MapId, new Guid("4c042fe6-123f-46ad-a123-23c54ffa9770"), Standing, supportProbeDistance: probeDistance);
        using var free = new GravitasNavigator2D(navigation, CreateCapsule(physics, right, Standing),
            MapId, new Guid("108feade-5baf-4fb7-bab7-92f6ac3ccd2b"), Standing, settings, supportProbeDistance: probeDistance);
        var standalone = new NavMotor2D(navigation, NavigationMode2D.SideView,
            new NavigationMotionResult2D(controlled.Pose, controlled.SupportStatus, controlled.Support),
            profile.CreateForActor(), Standing.Capabilities, Standing.MinimumSupportNormalDot);
        var steer = new TrekRequest2D(-Vector2d.Right, false).WithControlledDescent();
        AdvanceBoth(default);
        AdvanceBoth(default);
        AdvanceBoth(steer);
        var controlledX = left.X - Fixed64.FromFraction(controlEighths, 16);
        var freeX = right.X - Fixed64.Half;
        controlled.Velocity.Should().Be(new Vector2d(-(Fixed64)controlEighths, -Fixed64.FromFraction(7, 4)));
        controlled.Facing.Should().Be(-Vector2d.Right);
        free.Velocity.Should().Be(new Vector2d(-(Fixed64)8, -(Fixed64)3));
        AssertAcceptedPose(controlled, new Vector2d(controlledX, startHeight - Fixed64.FromFraction(19, 64)));
        AssertAcceptedPose(free, new Vector2d(freeX, startHeight - Fixed64.FromFraction(6, 16)));

        var deploy = default(TrekRequest2D).WithControlledDescent();
        for (int i = 0; i < 24 && !controlled.IsGrounded; i++)
            AdvanceBoth(deploy);
        controlled.IsGrounded.Should().BeTrue();
        free.IsGrounded.Should().BeTrue();
        var landing = Fixed64.One + Fixed64.Half;
        AssertAcceptedPose(controlled, new Vector2d(controlledX, landing));
        AssertAcceptedPose(free, new Vector2d(freeX, landing));
        AdvanceBoth(deploy);
        controlled.Velocity.Should().Be(Vector2d.Zero);
        AdvanceBoth(steer);
        AssertAcceptedPose(controlled, new Vector2d(controlledX - Fixed64.Half, landing));
        controlled.Velocity.Should().Be(-Vector2d.Right * (Fixed64)8);

        void AdvanceBoth(TrekRequest2D input)
        {
            navigation.Simulate();
            physics.Simulate();
            var request = standalone.PrepareFrameMotion(input);
            controlled.PrepareFrameMotion(input);
            free.PrepareFrameMotion(input);
            controlled.Body.Agent.Transform.WorldPositionXZ.Should().Be(request.Target.Center);
            physics.LateSimulate();
            controlled.CommitFrameMotion();
            free.CommitFrameMotion();
            standalone.CommitFrameMotion(new NavigationMotionResult2D(controlled.Pose, controlled.SupportStatus, controlled.Support));
            standalone.Pose.Should().Be(controlled.Pose);
            standalone.Velocity.Should().Be(controlled.Velocity);
            standalone.IsGrounded.Should().Be(controlled.IsGrounded);
            navigation.LateSimulate();
        }
    }

    [Fact]
    public void SideViewFall_ResumesBoundedGravityOnReleaseAndCommitsTheClippedLanding()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddBox(physics, Vector2d.Zero, new Vector2d(9, 1));
        var settings = NavigationMotorSettings2D.SideView((Fixed64)5);
        var profile = new LocomotionProfile2D(settings)
            .WithMove(new MoveLocomotion2D((Fixed64)32, (Fixed64)16, maxAirSpeed: Fixed64.Two))
            .WithControlledDescent(Fixed64.One, (Fixed64)32);
        var start = new Vector2d(Fixed64.Zero, Fixed64.FromFraction(42, 16));
        using var actor = new GravitasNavigator2D(profile, navigation, CreateCapsule(physics, start, Standing),
            MapId, new Guid("d94ffc3a-c535-4665-9089-999efcc48063"), Standing,
            supportProbeDistance: Fixed64.FromFraction(1, 64));
        actor.Motor.Handler.Forces.TerminalVelocity = (Fixed64)3;
        var move = new TrekRequest2D(Vector2d.Right, false);
        var brake = default(TrekRequest2D).WithControlledDescent();

        // At 16 Hz, air acceleration and gravity each change speed by one per frame.
        Step(move, 1, -1);
        Step(move, 2, -2);
        Step(move, 2, -3);
        Step(default, 1, -3);
        Step(brake, 0, -1);
        Step(brake, 0, -1);
        Step(default, 0, -2);
        Step(default, 0, -3);
        actor.Motor.Handler.Fall!.IsFalling.Should().BeTrue();
        actor.IsGrounded.Should().BeFalse();

        // Only 2/16 of clearance remains for a 3/16 step. Publish the accepted velocity.
        Step(default, 0, -2);
        actor.IsGrounded.Should().BeTrue();
        actor.Motor.Handler.Fall!.IsFalling.Should().BeFalse();
        var landed = new Vector2d(Fixed64.FromFraction(6, 16), Fixed64.FromFraction(3, 2));
        AssertAcceptedPose(actor, landed);
        Step(default, 0, 0);
        AssertAcceptedPose(actor, landed);

        void Step(TrekRequest2D input, int horizontal, int vertical)
        {
            navigation.Simulate();
            physics.Simulate();
            actor.PrepareFrameMotion(input);
            physics.LateSimulate();
            actor.CommitFrameMotion();
            navigation.LateSimulate();
            actor.Velocity.Should().Be(new Vector2d(horizontal, vertical));
        }
    }

    [Fact]
    public void SideViewMove_UsesEachActorsGroundOrAirRatesUntilLanding()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddBox(physics, Vector2d.Zero, new Vector2d(9, 1));
        var settings = NavigationMotorSettings2D.SideView((Fixed64)5);
        var profile = new LocomotionProfile2D(settings).WithMove(
            new MoveLocomotion2D((Fixed64)32, (Fixed64)16, (Fixed64)48, (Fixed64)32));
        var left = new Vector2d(-Fixed64.Two, Fixed64.FromFraction(3, 2));
        var right = new Vector2d(Fixed64.Two, Fixed64.FromFraction(5, 2));
        var probe = Fixed64.FromFraction(1, 64);
        using var walker = new GravitasNavigator2D(profile, navigation, CreateCapsule(physics, left, Standing),
            MapId, new Guid("29745882-747a-4991-a75d-c911d79677bd"), Standing, supportProbeDistance: probe);
        using var faller = new GravitasNavigator2D(profile.CreateForActor(), navigation, CreateCapsule(physics, right, Standing),
            MapId, new Guid("4149ebac-1a52-455c-9ae8-d308525a5be8"), Standing, supportProbeDistance: probe);
        walker.RefreshSupport();
        faller.RefreshSupport();
        walker.IsGrounded.Should().BeTrue();
        faller.IsGrounded.Should().BeFalse();

        Step(Vector2d.Right, 2, 1);
        Step(Vector2d.Right, 4, 2);
        Step(Vector2d.Right, 5, 3);
        Step(null, 2, 1);
        Step(Vector2d.Zero, 0, 0);
        AssertAcceptedPose(walker, left + Vector2d.Right * Fixed64.FromFraction(13, 16));
        AssertAcceptedPose(faller, right + new Vector2d(Fixed64.FromFraction(7, 16), -Fixed64.FromFraction(15, 16)));
        faller.IsGrounded.Should().BeFalse();
        Step(null, 0, 0);
        faller.IsGrounded.Should().BeTrue();
        Step(Vector2d.Right, 2, 2);
        walker.Motor.Handler.Move.IsEnabled = false;
        Step(Vector2d.Right, 0, 4);

        void Step(Vector2d? input, int walkerSpeed, int fallerSpeed)
        {
            navigation.Simulate();
            physics.Simulate();
            walker.PrepareFrameMotion(input);
            faller.PrepareFrameMotion(input);
            physics.LateSimulate();
            walker.CommitFrameMotion();
            faller.CommitFrameMotion();
            navigation.LateSimulate();
            walker.Velocity.Should().Be(Vector2d.Right * (Fixed64)walkerSpeed);
            faller.Velocity.X.Should().Be((Fixed64)fallerSpeed);
        }
    }

    [Fact]
    public void SideViewJump_TapHoldAndCeilingContactUseEachActorsAcceptedAscent()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddBox(physics, Vector2d.Zero, new Vector2d(9, 1));
        // The right capsule has half a unit of clearance above its top cap.
        AddBox(physics, new Vector2d(Fixed64.Two, Fixed64.FromFraction(7, 2)), new Vector2d(1, 1));
        var body = new NavigationAgentProfile2D(NavigationMode2D.SideView, Standing.Radius, Standing.AxisLength,
            Fixed64.Zero, Fixed64.Zero, Standing.MinimumSupportNormalDot, TraversalMedia.Solid, TraversalCapability.Jump);
        var settings = NavigationMotorSettings2D.SideView(Fixed64.Zero, (Fixed64)4);
        var profile = new LocomotionProfile2D(settings)
            .WithJump(new JumpLocomotion2D(Fixed64.One, Fixed64.Half, Fixed64.Zero));
        var floor = Fixed64.FromFraction(3, 2);
        using var tap = Create(-Fixed64.Two, new Guid("baf33266-7539-47d7-a454-f2e8d5d428d6"));
        using var hold = Create(Fixed64.Zero, new Guid("57af5ca2-8c7e-463b-a27c-84b88643cdc7"));
        using var clipped = Create(Fixed64.Two, new Guid("fba2aeb7-0007-438a-97a8-d0bdbf7d6c1e"));

        var launch = new TrekRequest2D(null, true);
        var sustain = default(TrekRequest2D).WithJumpHeld();
        Step(launch, launch);
        Step(default, sustain);
        Step(default, sustain);
        AssertAcceptedPose(clipped, new Vector2d(2, 2));
        clipped.Velocity.Should().Be(Vector2d.Zero);
        Step(default, sustain);
        clipped.Velocity.Should().Be(-Vector2d.Forward);
        Step(default, sustain);

        // At 16 Hz a tap gains (4 + 3 + 2 + 1) / 16. Holding cancels four gravity steps.
        AssertAcceptedPose(tap, new Vector2d(-Fixed64.Two, floor + Fixed64.FromFraction(10, 16)));
        AssertAcceptedPose(hold, new Vector2d(Fixed64.Zero, floor + Fixed64.FromFraction(20, 16)));
        tap.Velocity.Should().Be(Vector2d.Zero);
        hold.Velocity.Y.Should().Be((Fixed64)4);
        Step(default, sustain);
        hold.Velocity.Y.Should().Be((Fixed64)3);
        for (int i = 0; i < 12 && !hold.IsGrounded; i++)
            Step(default, sustain);
        tap.IsGrounded.Should().BeTrue();
        hold.IsGrounded.Should().BeTrue();
        clipped.IsGrounded.Should().BeTrue();
        Step(default, sustain);
        AssertAcceptedPose(hold, new Vector2d(Fixed64.Zero, floor));

        GravitasNavigator2D Create(Fixed64 x, Guid id)
        {
            var capsule = CreateCapsule(physics, new Vector2d(x, floor), body);
            var actor = new GravitasNavigator2D(profile.CreateForActor(), navigation, capsule, MapId, id, body,
                supportProbeDistance: Fixed64.FromFraction(1, 64));
            actor.RefreshSupport();
            return actor;
        }

        void Step(TrekRequest2D tapped, TrekRequest2D held)
        {
            navigation.Simulate();
            physics.Simulate();
            tap.PrepareFrameMotion(tapped);
            hold.PrepareFrameMotion(held);
            clipped.PrepareFrameMotion(held);
            physics.LateSimulate();
            tap.CommitFrameMotion();
            hold.CommitFrameMotion();
            clipped.CommitFrameMotion();
            navigation.LateSimulate();
        }
    }

    [Fact]
    public void SideView_ShouldCommitAnOptionalJumpWithOnePhysicsResolveForBothActors()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddBox(physics, Vector2d.Zero, new Vector2d(9, 1));
        var bodyProfile = new NavigationAgentProfile2D(NavigationMode2D.SideView, Standing.Radius, Standing.AxisLength,
            Fixed64.Zero, Fixed64.Zero, Standing.MinimumSupportNormalDot, TraversalMedia.Solid, TraversalCapability.Jump);
        var speed = NavigationMotorSettings2D.SideView((Fixed64)16, (Fixed64)4);
        var jumperProfile = new LocomotionProfile2D(speed);
        var walkerProfile = jumperProfile.CreateForActor();
        var left = new Vector2d(-(Fixed64)2, Fixed64.One + Fixed64.Half);
        var right = new Vector2d(Fixed64.Two, left.Y);
        using var jumper = new GravitasNavigator2D(jumperProfile, navigation, CreateCapsule(physics, left, bodyProfile), MapId,
            new Guid("924bf165-7017-4b87-9cf0-d8e27871bc4a"), bodyProfile, supportProbeDistance: Fixed64.Quarter);
        using var walker = new GravitasNavigator2D(walkerProfile.WithoutJump(), navigation, CreateCapsule(physics, right, bodyProfile),
            MapId, new Guid("9fe9c190-59a4-474f-ac0a-9c90d0c6dee8"), bodyProfile, supportProbeDistance: Fixed64.Quarter);
        jumper.RefreshSupport();
        walker.RefreshSupport();
        jumper.IsGrounded.Should().BeTrue();
        walker.IsGrounded.Should().BeTrue();

        var order = new List<string>();
        jumper.CommittedCellChanged += cell =>
        {
            Assert.Equal(cell, jumper.LastCommittedCell);
            order.Add("cell");
        };
        jumper.Motor.Events.OnStartJump = _ =>
        {
            Assert.Equal(1, jumper.Motor.Handler.JumpCount);
            AssertAcceptedPose(jumper, left + new Vector2d(Fixed64.One, Fixed64.FromFraction(3, 16)));
            order.Add("jump");
        };
        walker.Motor.Events.OnStartJump = _ => order.Add("walker");

        var command = new TrekRequest2D(Vector2d.Right, true);
        AdvanceBoth();
        Assert.Equal(new[] { "cell", "jump" }, order);
        order.Clear();

        AssertAcceptedPose(jumper, left + new Vector2d(Fixed64.One, Fixed64.FromFraction(3, 16)));
        AssertAcceptedPose(walker, right + Vector2d.Right);
        jumper.Velocity.Should().Be(new Vector2d((Fixed64)16, (Fixed64)3));
        walker.Velocity.Should().Be(Vector2d.Right * (Fixed64)16);
        jumper.IsGrounded.Should().BeFalse();
        walker.IsGrounded.Should().BeTrue();

        var support = walker.Support;
        jumper.SetLocomotionProfile(jumperProfile.WithoutJump());
        walker.SetLocomotionProfile(walkerProfile);
        walker.IsGrounded.Should().BeTrue();
        walker.Support.Should().Be(support);
        AdvanceBoth();

        AssertAcceptedPose(jumper, left + new Vector2d(Fixed64.Two, Fixed64.FromFraction(5, 16)));
        AssertAcceptedPose(walker, right + new Vector2d(Fixed64.Two, Fixed64.FromFraction(3, 16)));
        jumper.Velocity.Y.Should().Be(Fixed64.Two);
        walker.Velocity.Y.Should().Be((Fixed64)3);
        Assert.Equal(new[] { "cell", "walker" }, order);

        void AdvanceBoth()
        {
            navigation.Simulate();
            physics.Simulate();
            jumper.PrepareFrameMotion(command);
            walker.PrepareFrameMotion(command);
            physics.LateSimulate();
            jumper.CommitFrameMotion();
            walker.CommitFrameMotion();
            navigation.LateSimulate();
        }
    }

    [Fact]
    public void SideView_ShouldReportUnavailableForAnUnrepresentableSupportProbe()
    {
        using var world = new GridWorld();
        using TrailblazerWorldContext navigation = TrailblazerWorldContext.Attach(world);
        using GravitasWorldContext physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        Vector2d start = -Vector2d.Forward;
        SolidBody2D body = CreateCapsule(physics, start, Compact);
        using var navigator = new GravitasNavigator2D(navigation, body, MapId,
            new Guid("3040c3be-0b7c-4600-91d2-f63c25bc189f"), Compact,
            NavigationMotorSettings2D.SideView((Fixed64)16),
            supportProbeDistance: Fixed64.MaxValue);

        navigator.RefreshSupport();

        navigator.SupportStatus.Should().Be(NavigationSupportStatus.Unavailable);
        navigator.Support.Should().BeNull();
        navigator.IsGrounded.Should().BeFalse();
        navigator.Pose.Center.Should().Be(start);
    }

    [Fact]
    public void SideView_ShouldCommitTheRealFloorWitnessAndClearItAfterRemoval()
    {
        using var world = new GridWorld();
        using TrailblazerWorldContext navigation = TrailblazerWorldContext.Attach(world);
        using GravitasWorldContext physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        LSAABBoxCollider2D floor = AddBox(physics, Vector2d.Zero, new Vector2d(9, 1));
        var start = new Vector2d(Fixed64.Zero, Fixed64.One + Fixed64.Half);
        SolidBody2D body = CreateCapsule(physics, start, Standing);
        using var navigator = CreateNavigator(navigation, body, Standing);

        navigator.RefreshSupport();
        navigator.IsGrounded.Should().BeTrue();
        navigator.SupportStatus.Should().Be(NavigationSupportStatus.Found);
        navigator.Support!.Value.Point.Should().Be(Vector2d.Forward * Fixed64.Half);
        navigator.Support.Value.Normal.Should().Be(Vector2d.Forward);
        navigator.Support.Value.Friction.Should().Be(floor.Material.DynamicFriction);

        AdvanceRider(navigation, physics, navigator, Vector2d.Right);

        Vector2d accepted = start + Vector2d.Right;
        body.Position.Should().Be(accepted);
        navigator.Pose.Center.Should().Be(accepted);
        navigator.Pose.RotationRadians.Should().Be(Fixed64.Zero);
        navigator.Support!.Value.Point.Should().Be(new Vector2d(Fixed64.One, Fixed64.Half));
        body.Agent.Transform.WorldPosition.Should().Be(new Vector3d(accepted.X, HostY, accepted.Y));

        floor.Deactivate();
        navigator.RefreshSupport();
        navigator.SupportStatus.Should().Be(NavigationSupportStatus.NoSupport);
        navigator.IsGrounded.Should().BeFalse();
        navigator.Support.Should().BeNull();
    }

    [Fact]
    public void SideView_ShouldLandOnTheSlopeAndFollowItsTangent()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics, x => (x, (Fixed64)x - Fixed64.Half, (Fixed64)x + Fixed64.Half));
        var slope = new LSPolygonCollider2D(new Vector2d(-8, -8), new Vector2d(8, -8), new Vector2d(8, 8));
        slope.InitializeWithNoBody(CreateAgent(physics, Vector2d.Zero));
        Vector2d start = Vector2d.Forward * Fixed64.Two;
        SolidBody2D body = CreateCapsule(physics, start, Standing);
        using var navigator = CreateNavigator(navigation, body, Standing);
        navigator.Motor.Handler.Forces.GravityForce = (Fixed64)256;

        navigator.RefreshSupport();
        navigator.SupportStatus.Should().Be(NavigationSupportStatus.NoSupport);
        AdvanceRider(navigation, physics, navigator, Vector2d.Zero);

        // The upper edge is z = x. The lower cap touches one radius above this line.
        var diagonal = Fixed64.FromRaw(3037000500);
        var accepted = new Vector2d(Fixed64.Zero, Fixed64.Half + diagonal);
        var witness = new Vector2d(diagonal * Fixed64.Half, diagonal * Fixed64.Half);
        var normal = new Vector2d(-diagonal, diagonal);
        AssertAcceptedPose(navigator, accepted);
        navigator.Velocity.Should().Be((accepted - start) * (Fixed64)16);
        navigator.Support!.Value.Point.Should().Be(witness);
        navigator.Support.Value.Normal.Should().Be(normal);
        navigator.IsGrounded.Should().BeTrue();

        AdvanceRider(navigation, physics, navigator, Vector2d.Right * Fixed64.Quarter);

        var tangent = new Vector2d(diagonal, diagonal) * Fixed64.Quarter;
        AssertAcceptedPose(navigator, accepted + tangent);
        navigator.Velocity.Should().Be(tangent * (Fixed64)16);
        navigator.Support!.Value.Normal.Should().Be(normal);
        navigator.IsGrounded.Should().BeTrue();
        navigator.LastCommittedCell!.Value.Address.Should().Be(new NavigationCellAddress(MapId, new VoxelIndex(4, 0, 5)));
    }

    [Fact]
    public void SideView_ShouldLoseSupportAtTheLedgeAndCommitTheClippedLanding()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        Fixed64 lowerTop = -Fixed64.FromFraction(3, 8);
        PublishFloorMap(world, navigation, physics, x => x <= 0 ? (0, Fixed64.Half, Fixed64.Half) : (0, lowerTop, lowerTop));
        AddBox(physics, new Vector2d(-2, 0), new Vector2d(5, 1));
        AddBox(physics, new Vector2d((Fixed64)2 + Fixed64.Half, lowerTop - Fixed64.Half), new Vector2d(4, 1));
        var start = new Vector2d(Fixed64.Zero, Fixed64.One + Fixed64.Half);
        SolidBody2D body = CreateCapsule(physics, start, Standing);
        using var navigator = CreateNavigator(navigation, body, Standing);
        navigator.Motor.Handler.Forces.GravityForce = (Fixed64)128;

        navigator.RefreshSupport();
        navigator.IsGrounded.Should().BeTrue();
        navigator.Support!.Value.Point.Should().Be(Vector2d.Forward * Fixed64.Half);
        AdvanceRider(navigation, physics, navigator, Vector2d.Right);

        Vector2d ledgeExit = start + Vector2d.Right;
        AssertAcceptedPose(navigator, ledgeExit);
        navigator.SupportStatus.Should().Be(NavigationSupportStatus.NoSupport);
        navigator.IsGrounded.Should().BeFalse();
        AdvanceRider(navigation, physics, navigator, Vector2d.Zero);

        Vector2d falling = ledgeExit - Vector2d.Forward * Fixed64.Half;
        AssertAcceptedPose(navigator, falling);
        navigator.Velocity.Should().Be(-Vector2d.Forward * (Fixed64)8);
        navigator.SupportStatus.Should().Be(NavigationSupportStatus.NoSupport);
        AdvanceRider(navigation, physics, navigator, Vector2d.Zero);

        var landed = new Vector2d(Fixed64.One, lowerTop + Fixed64.One);
        AssertAcceptedPose(navigator, landed);
        navigator.Velocity.Should().Be(-Vector2d.Forward * (Fixed64)6);
        navigator.Support!.Value.Point.Should().Be(new Vector2d(Fixed64.One, lowerTop));
        navigator.IsGrounded.Should().BeTrue();
        navigator.LastCommittedCell!.Value.Address.Should().Be(new NavigationCellAddress(MapId, new VoxelIndex(5, 0, 5)));

        AdvanceRider(navigation, physics, navigator, Vector2d.Zero);
        AssertAcceptedPose(navigator, landed);
        navigator.Velocity.Should().Be(Vector2d.Zero);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SideViewJump_CarriesOnceThenInheritsCarrierSpeedOnlyUntilLanding(bool transfer)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        var floor = AddBox(physics, Vector2d.Zero, new Vector2d(9, 1));
        var start = new Vector2d(Fixed64.Zero, Fixed64.One + Fixed64.Half);
        var body = new NavigationAgentProfile2D(NavigationMode2D.SideView, Standing.Radius, Standing.AxisLength,
            Fixed64.Zero, Fixed64.Zero, Standing.MinimumSupportNormalDot, TraversalMedia.Solid, TraversalCapability.Jump);
        var settings = NavigationMotorSettings2D.SideView(Fixed64.Zero, (Fixed64)4);
        var profile = new LocomotionProfile2D(settings);
        using var rider = new GravitasNavigator2D(transfer ? profile.WithPlatform() : profile, navigation,
            CreateCapsule(physics, start, body), MapId, new Guid("b49464bb-7929-41d7-beda-92c559436f8a"), body,
            supportProbeDistance: Fixed64.FromFraction(1, 64), carrierIdentity: c => ReferenceEquals(c, floor) ? (19, 1L) : null);
        rider.RefreshSupport();
        rider.Support!.Value.Carrier!.Value.StableId.Should().Be(19);

        // The floor travels at two units per second for the launch frame only.
        var carry = Fixed64.FromFraction(1, 8);
        floor.Agent.Transform.TrySetWorldPosition(new Vector3d(carry, HostY, Fixed64.Zero)).Should().BeTrue();
        floor.Simulate();
        AdvanceRider(navigation, physics, rider, jumpRequested: true);
        AssertAcceptedPose(rider, start + new Vector2d(carry, Fixed64.FromFraction(3, 16)));
        rider.IsGrounded.Should().BeFalse();

        // At 16 Hz gravity takes one unit of speed per step. The seventh step returns to the floor.
        var x = carry;
        foreach (int height in new[] { 5, 6, 6, 5, 3, 0 })
        {
            AdvanceRider(navigation, physics, rider);
            x += transfer ? carry : Fixed64.Zero;
            AssertAcceptedPose(rider, start + new Vector2d(x, Fixed64.FromFraction(height, 16)));
            rider.IsGrounded.Should().Be(height == 0);
        }

        AdvanceRider(navigation, physics, rider);
        AssertAcceptedPose(rider, new Vector2d(x, start.Y));
        rider.Velocity.Should().Be(Vector2d.Zero);
    }

    [Fact]
    public void SideView_ShouldCarryTheSampledAnchorOnceAndRebindAChangedCarrierIdentity()
    {
        using var world = new GridWorld();
        using TrailblazerWorldContext navigation = TrailblazerWorldContext.Attach(world);
        using GravitasWorldContext physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        LSAABBoxCollider2D floor = AddBox(physics, Vector2d.Zero, new Vector2d(9, 1));
        var start = new Vector2d(Fixed64.Quarter, Fixed64.One + Fixed64.Half);
        SolidBody2D body = CreateCapsule(physics, start, Standing);
        const int carrierId = 19;
        long lifetime = 1;
        bool registeredAsCarrier = true;
        using var navigator = CreateNavigator(navigation, body, Standing,
            collider => registeredAsCarrier && ReferenceEquals(collider, floor) ? (carrierId, lifetime) : null);

        navigator.RefreshSupport();
        var localAnchor = new Vector2d(Fixed64.Quarter, Fixed64.Half);
        NavigationCarrier2D carrier = navigator.Support!.Value.Carrier!.Value;
        carrier.StableId.Should().Be(carrierId);
        carrier.Lifetime.Should().Be(lifetime);
        carrier.Pose.Center.Should().Be(Vector2d.Zero);
        carrier.LocalAnchor.Should().Be(localAnchor);

        MoveFloor(Fixed64.One);
        AdvanceRider(navigation, physics, navigator);

        Vector2d carried = start + Vector2d.Right;
        body.Position.Should().Be(carried);
        navigator.Pose.Center.Should().Be(carried);
        navigator.Support!.Value.Point.Should().Be(localAnchor + Vector2d.Right);
        carrier = navigator.Support.Value.Carrier!.Value;
        carrier.Pose.Center.Should().Be(Vector2d.Right);
        carrier.LocalAnchor.Should().Be(localAnchor);

        AdvanceRider(navigation, physics, navigator);
        navigator.Pose.Center.Should().Be(carried);
        navigator.Velocity.Should().Be(Vector2d.Zero);

        lifetime++;
        MoveFloor((Fixed64)2);
        AdvanceRider(navigation, physics, navigator);
        navigator.Pose.Center.Should().Be(carried);
        body.Position.Should().Be(carried);
        navigator.IsGrounded.Should().BeTrue();
        carrier = navigator.Support!.Value.Carrier!.Value;
        carrier.StableId.Should().Be(carrierId);
        carrier.Lifetime.Should().Be(lifetime);
        carrier.LocalAnchor.Should().Be(localAnchor - Vector2d.Right);

        registeredAsCarrier = false;
        MoveFloor((Fixed64)3);
        AdvanceRider(navigation, physics, navigator);
        navigator.Pose.Center.Should().Be(carried);
        navigator.IsGrounded.Should().BeTrue();
        navigator.Support!.Value.Carrier.Should().BeNull();

        void MoveFloor(Fixed64 x)
        {
            floor.Agent.Transform.TrySetWorldPosition(new Vector3d(x, HostY, Fixed64.Zero)).Should().BeTrue();
            floor.Simulate();
            floor.Center.Should().Be(new Vector2d(x, Fixed64.Zero));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, false)]
    [InlineData(true, true)]
#endif
    public void SideView_ShouldReplayTheRotatingCarrierFromABodyFirstCheckpoint(bool memoryPack, bool bounded)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics, _ => (1, Fixed64.One, Fixed64.One));
        var square = new LSPolygonCollider2D(new Vector2d(-1, -1), new Vector2d(1, -1),
            new Vector2d(1, 1), new Vector2d(-1, 1));
        var carrier = new SolidBody2D(CreateAgent(physics, Vector2d.Zero), square);
        carrier.Initialize(Vector2d.Zero, motionType: PhysicsMobilityType.Static);
        var height = Fixed64.One + Fixed64.Half;
        var start = new Vector2d(Fixed64.One, height);
        SolidBody2D body = CreateCapsule(physics, start, Compact);
        long lifetime = 1;
        using var navigator = CreateNavigator(navigation, body, Compact,
            collider => ReferenceEquals(collider, square) ? (19, lifetime) : null);
        if (bounded)
            navigator.ConfigureSupportQueryBudget(SupportBudget, new PhysicsQueryScratch(128, 16));
        navigator.RefreshSupport();
        navigator.IsGrounded.Should().BeTrue();
        var corner = new Vector2d(1, 1);
        navigator.Support!.Value.Point.Should().Be(corner);
        navigator.Support.Value.Carrier!.Value.LocalAnchor.Should().Be(corner);

        // This square occupies the same space after rotation, but the tracked corner has moved.
        carrier.SetRotation(Fixed64.HalfPi);
        AdvanceRider(navigation, physics, navigator, Vector2d.Zero);

        var accepted = new Vector2d(-Fixed64.One, height);
        AssertAcceptedPose(navigator, accepted);
        navigator.Velocity.Should().Be(-Vector2d.Right * (Fixed64)32);
        navigator.IsGrounded.Should().BeTrue();
        navigator.Support!.Value.Point.Should().Be(new Vector2d(-1, 1));
        NavigationCarrier2D support = navigator.Support.Value.Carrier!.Value;
        support.LocalAnchor.Should().Be(corner);
        support.Pose.Center.Should().Be(Vector2d.Zero);
        support.Pose.RotationRadians.Should().Be(Fixed64.HalfPi);
        navigator.LastCommittedCell!.Value.Address.Should().Be(CarrierCell(-1));

        object bodyRecord = GravitasRecordSnapshot.Save(body, memoryPack);
        object navigationRecord = GravitasRecordSnapshot.Save(navigator, memoryPack);
        var entries = new List<NavigationCellAddress?>();
        navigator.CommittedCellChanged += state => entries.Add(state?.Address);
        Replay();
        var firstEntries = entries.ToArray();
        firstEntries.Should().Equal(CarrierCell(1), CarrierCell(-1), CarrierCell(1));

        carrier.SetRotation(Fixed64.HalfPi);
        GravitasRecordSnapshot.Load(body, bodyRecord);
        GravitasRecordSnapshot.Load(navigator, navigationRecord);
        navigator.LastSupportQueryExecutionStatus.Should().BeNull();
        navigator.LastSupportQueryWork.Should().BeNull();
        lifetime++;
        navigator.RefreshSupport();
        navigator.LastSupportQueryExecutionStatus.Should().Be(bounded
            ? PhysicsQueryExecutionStatus.Completed : (PhysicsQueryExecutionStatus?)null);
        var restored = navigator.Support!.Value.Carrier!.Value;
        restored.Lifetime.Should().Be(lifetime);
        restored.LocalAnchor.Should().Be(corner);
        entries.Clear();
        Replay();
        entries.Should().Equal(firstEntries);

        void Replay()
        {
            Fixed64 previousX = -Fixed64.One;
            for (int frame = 0; frame < 32; frame++)
            {
                bool rotated = frame / 8 % 2 == 0;
                carrier.SetRotation(rotated ? Fixed64.HalfPi : Fixed64.Zero);
                int x = rotated ? -1 : 1;
                var expected = new Vector2d((Fixed64)x, height);
                AdvanceRider(navigation, physics, navigator, Vector2d.Zero);
                AssertAcceptedPose(navigator, expected);
                navigator.Velocity.Should().Be(new Vector2d(((Fixed64)x - previousX) * (Fixed64)16, Fixed64.Zero));
                navigator.IsGrounded.Should().BeTrue();
                var sample = navigator.Support!.Value.Carrier!.Value;
                sample.LocalAnchor.Should().Be(corner);
                sample.Pose.RotationRadians.Should().Be(rotated ? Fixed64.HalfPi : Fixed64.Zero);
                navigator.LastCommittedCell!.Value.Address.Should().Be(CarrierCell(x));
                previousX = (Fixed64)x;
            }
        }

        static NavigationCellAddress CarrierCell(int x) => new(MapId, new VoxelIndex(x + 4, 0, 5));
    }

    [Fact]
    public void SideView_BoundedSupportShouldDropStaleCarryAndContinueGravityUntilRecovery()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        LSAABBoxCollider2D floor = AddBox(physics, Vector2d.Zero, new Vector2d(9, 1));
        Vector2d standing = Vector2d.Forward * (Fixed64.One + Fixed64.Half);
        Vector2d start = standing + Vector2d.Forward * Fixed64.FromFraction(1, 8);
        SolidBody2D body = CreateCapsule(physics, start, Standing);
        using var navigator = CreateNavigator(navigation, body, Standing,
            collider => ReferenceEquals(collider, floor) ? (19, 1L) : null);
        var scratch = new PhysicsQueryScratch(128, 16);

        Action missingScratch = () => navigator.ConfigureSupportQueryBudget(SupportBudget, null!);
        missingScratch.Should().Throw<ArgumentNullException>().WithParameterName("scratch");
        navigator.ConfigureSupportQueryBudget(SupportBudget, scratch);
        navigator.RefreshSupport();
        navigator.IsGrounded.Should().BeTrue();
        navigator.Support!.Value.Carrier!.Value.StableId.Should().Be(19);
        navigator.LastSupportQueryExecutionStatus.Should().Be(PhysicsQueryExecutionStatus.Completed);
        navigator.LastSupportQueryWork!.Value.Discovery.Should().BeGreaterThan(0UL);

        navigator.ConfigureSupportQueryBudget(default, scratch);
        navigator.LastSupportQueryExecutionStatus.Should().BeNull();
        navigator.LastSupportQueryWork.Should().BeNull();
        navigation.Simulate();
        physics.Simulate();
        navigator.PrepareFrameMotion();
        Action configure = () => navigator.ConfigureSupportQueryBudget(SupportBudget, scratch);
        configure.Should().Throw<InvalidOperationException>();
        Action clear = navigator.ClearSupportQueryBudget;
        clear.Should().Throw<InvalidOperationException>();
        physics.LateSimulate();
        navigator.CommitFrameMotion();
        navigation.LateSimulate();
        AssertUnavailable(start);

        MoveFloor(Fixed64.One);
        AdvanceRider(navigation, physics, navigator);
        AssertUnavailable(start - Vector2d.Forward * Fixed64.FromFraction(1, 16));
        navigator.Velocity.Should().Be(-Vector2d.Forward);

        navigator.ConfigureSupportQueryBudget(SupportBudget, scratch);
        AdvanceRider(navigation, physics, navigator);
        AssertAcceptedPose(navigator, standing);
        navigator.IsGrounded.Should().BeTrue();
        navigator.Support!.Value.Carrier!.Value.Pose.Center.Should().Be(Vector2d.Right);
        navigator.LastSupportQueryExecutionStatus.Should().Be(PhysicsQueryExecutionStatus.Completed);

        MoveFloor(Fixed64.Two);
        AdvanceRider(navigation, physics, navigator);
        AssertAcceptedPose(navigator, standing + Vector2d.Right);

        floor.Deactivate();
        AdvanceRider(navigation, physics, navigator);
        navigator.SupportStatus.Should().Be(NavigationSupportStatus.NoSupport);
        navigator.LastSupportQueryExecutionStatus.Should().Be(PhysicsQueryExecutionStatus.Completed);

        navigator.ClearSupportQueryBudget();
        navigator.RefreshSupport();
        navigator.SupportStatus.Should().Be(NavigationSupportStatus.NoSupport);
        navigator.LastSupportQueryExecutionStatus.Should().BeNull();
        navigator.LastSupportQueryWork.Should().BeNull();

        void AssertUnavailable(Vector2d accepted)
        {
            AssertAcceptedPose(navigator, accepted);
            navigator.SupportStatus.Should().Be(NavigationSupportStatus.Unavailable);
            navigator.IsGrounded.Should().BeFalse();
            navigator.Support.Should().BeNull();
            navigator.LastSupportQueryExecutionStatus.Should().Be(PhysicsQueryExecutionStatus.WorkBudgetExceeded);
            navigator.LastSupportQueryWork.Should().Be(default(PhysicsQueryWork));
        }

        void MoveFloor(Fixed64 x)
        {
            floor.Agent.Transform.TrySetWorldPosition(new Vector3d(x, HostY, Fixed64.Zero)).Should().BeTrue();
            floor.Simulate();
        }
    }

    [Fact]
    public void SideView_PostureShouldRejectTheRealCeilingAndExpandAtTheSameFootAfterRemoval()
    {
        using var world = new GridWorld();
        using TrailblazerWorldContext navigation = TrailblazerWorldContext.Attach(world);
        using GravitasWorldContext physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddBox(physics, Vector2d.Zero, new Vector2d(9, 1));
        LSAABBoxCollider2D ceiling = AddBox(physics, new Vector2d(Fixed64.Zero, (Fixed64)2),
            new Vector2d((Fixed64)4, Fixed64.Half));
        Vector2d start = Vector2d.Forward;
        SolidBody2D body = CreateCapsule(physics, start, Compact);
        Action bindCircle = () => new GravitasNavigator2D(navigation, body, MapId,
            new Guid("3040c3be-0b7c-4600-91d2-f63c25bc189f"),
            new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Half,
                Fixed64.Zero, Fixed64.Zero, Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None),
            NavigationMotorSettings2D.TopDown(Fixed64.One));
        bindCircle.Should().Throw<ArgumentException>().WithParameterName("body");
        using var navigator = CreateNavigator(navigation, body, Compact);
        LSCollider2D originalCollider = body.Collider;
        navigator.RefreshSupport();
        Vector2d foot = navigator.Support!.Value.Point;

        navigator.TryReplaceNavigationProfile(Standing).Should().Be(NavigationProfileReplacementStatus.PhysicalFitRejected);
        navigator.NavigationProfile.Should().Be(Compact);
        navigator.Pose.Center.Should().Be(start);
        navigator.Support!.Value.Point.Should().Be(foot);
        body.Position.Should().Be(start);
        body.Collider.Should().BeSameAs(originalCollider);

        ceiling.Deactivate();
        navigator.TryReplaceNavigationProfile(Standing).Should().Be(NavigationProfileReplacementStatus.Applied);
        navigator.NavigationProfile.Should().Be(Standing);
        Vector2d accepted = start + Vector2d.Forward * Fixed64.Half;
        navigator.Pose.Center.Should().Be(accepted);
        body.Position.Should().Be(accepted);
        body.Agent.Transform.WorldPosition.Should().Be(new Vector3d(accepted.X, HostY, accepted.Y));
        body.Collider.Should().BeSameAs(originalCollider);
        body.Collider.Should().BeOfType<LSCapsuleCollider2D>().Which.Height.Should().Be((Fixed64)2);
        body.Collider.Material.Should().Be(PhysicsMaterial.Frictionless);
        navigator.SupportStatus.Should().Be(NavigationSupportStatus.Unavailable);

        navigator.RefreshSupport();
        navigator.Support!.Value.Point.Should().Be(foot);
        navigator.IsGrounded.Should().BeTrue();
    }

    private static void PublishFloorMap(GridWorld world, TrailblazerWorldContext navigation, GravitasWorldContext physics,
        Func<int, (int Z, Fixed64 Left, Fixed64 Right)>? surface = null)
    {
        Configure(navigation, physics);
        var grid = new GridConfiguration(new Vector3d(-4, 0, -4), new Vector3d(4, 0, 4));
        world.TryAddGrid(grid, out _).Should().BeTrue();
        var floor = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None, default,
            Fixed64.Zero, Fixed64.One, (Fixed64)3);
        var air = new NavigationCell(TraversalMedia.Gas, TraversalCapability.None, default,
            Fixed64.Zero, Fixed64.Zero, Fixed64.Zero);
        var builder = new NavigationMapBuilder(MapId, grid)
            .SetPlanarLayer(NavigationMode2D.SideView, 0, Fixed64.Zero).SetDefaultCell(air);
        for (int x = -4; x <= 4; x++)
        {
            var span = surface?.Invoke(x) ?? (0, Fixed64.Half, Fixed64.Half);
            var index = new VoxelIndex(x + 4, 0, span.Z + 4);
            builder.AddCell(index, floor).AddPlanarSupport(index,
                new Vector2d((Fixed64)x - Fixed64.Half, span.Left),
                new Vector2d((Fixed64)x + Fixed64.Half, span.Right));
        }
        GravitasPlanarMapFixture.Publish(navigation, physics, builder.Build());
    }

    private static LSAABBoxCollider2D AddBox(GravitasWorldContext physics, Vector2d center, Vector2d size) =>
        GravitasPlanarPhysicsFixture.AddBox(physics, center, size, HostY);

    private static SolidBody2D CreateCapsule(GravitasWorldContext physics, Vector2d center, NavigationAgentProfile2D profile) =>
        CreateKinematic(physics, center, HostY,
            new LSCapsuleCollider2D(profile.Radius, profile.AxisLength + profile.Radius * (Fixed64)2)
            {
                Material = PhysicsMaterial.Frictionless,
            });

    private static GravitasFixtureMatterAgent CreateAgent(GravitasWorldContext physics, Vector2d center) =>
        GravitasPlanarPhysicsFixture.CreateAgent(physics, center, HostY);

    private static void AdvanceRider(TrailblazerWorldContext navigation, GravitasWorldContext physics,
        GravitasNavigator2D navigator, Vector2d? move = null, bool jumpRequested = false)
    {
        navigation.Simulate();
        physics.Simulate();
        navigator.PrepareFrameMotion(new TrekRequest2D(move, jumpRequested));
        physics.LateSimulate();
        navigator.CommitFrameMotion();
        navigation.LateSimulate();
    }

    private static void AssertAcceptedPose(GravitasNavigator2D navigator, Vector2d expected)
    {
        navigator.Pose.Center.Should().Be(expected);
        navigator.Pose.RotationRadians.Should().Be(Fixed64.Zero);
        navigator.Body.Position.Should().Be(expected);
        navigator.Body.Collider.Center.Should().Be(expected);
        navigator.Body.Agent.Transform.WorldPosition.Should().Be(expected.ToVector3d(HostY));
    }

    private static GravitasNavigator2D CreateNavigator(TrailblazerWorldContext context, SolidBody2D body,
        NavigationAgentProfile2D profile, Func<LSCollider2D, (int StableId, long Lifetime)?>? carrierIdentity = null) =>
        new(context, body, MapId,
            new Guid("3040c3be-0b7c-4600-91d2-f63c25bc189f"), profile,
            NavigationMotorSettings2D.SideView((Fixed64)16),
            supportLayers: PhysicsLayerMask.All, supportProbeDistance: Fixed64.Quarter, carrierIdentity: carrierIdentity);

    private static NavigationAgentProfile2D CreateProfile(Fixed64 axisLength) => new(NavigationMode2D.SideView,
        Fixed64.Half, axisLength, Fixed64.Zero, Fixed64.Zero, Fixed64.Half,
        TraversalMedia.Solid, TraversalCapability.None);
}
