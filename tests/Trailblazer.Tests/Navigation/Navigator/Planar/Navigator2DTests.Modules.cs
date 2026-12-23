using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Exercises independent installations through the normal host submission barrier.</content>
public sealed partial class Navigator2DTests
{
    [Theory]
    [InlineData(8)]
    [InlineData(32)]
    public void MotorlessStepUsesWorldDistanceOnceAndStopsAtTheCenter(int frameRate)
    {
        using var context = CreateScene(false);
        context.SetFrameRate(frameRate);
        using var actor = new Host(context, default, Fixed64.Quarter, modules: NavigatorModules.Steering);
        actor.ConfigurePathRechecks(1, 0);
        Assert.Equal(NavigationGuideStatus.Success,
            actor.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget));
        Assert.Throws<InvalidOperationException>(() => actor.ApplyGuidedTrekRequest(Cell(2, 0),
            Policy.Key, PathAlgorithm.AStar, Budget, speed: TrekSpeed.Fast));
        Assert.Throws<InvalidOperationException>(() => actor.Simulate(default(TrekRequest2D).WithSpeed(TrekSpeed.Fast)));
        Assert.Throws<InvalidOperationException>(() => actor.SetGuidedTrekSpeed(TrekSpeed.Fast));
        var budget = (Fixed64)6 * context.DeltaTime;
        actor.SelectHostDisplacement = suggested =>
        {
            Assert.Equal(Vector2d.Right * budget, suggested);
            return suggested * Fixed64.Half;
        };
        StepHost(budget);
        Assert.Equal(Vector2d.Right * (budget * Fixed64.Half), actor.Pose.Center);
        Assert.Equal(Vector2d.Right * (Fixed64)3, actor.Velocity);
        actor.SelectHostDisplacement = null;
        StepHost(Fixed64.Two);
        Assert.Equal(Vector2d.Right, actor.Pose.Center);
        Assert.True(actor.HasArrived);

        void StepHost(Fixed64 distance)
        {
            context.Simulate();
            actor.Simulate(distance);
            actor.Accept(actor.Request.Target.Center);
            actor.LateSimulate();
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(NavigatorModules.All)]
    [InlineData(NavigatorModules.Motor)]
    [InlineData(NavigatorModules.Turning)]
    [InlineData(NavigatorModules.Steering)]
    [InlineData(NavigatorModules.Motor | NavigatorModules.Turning)]
    [InlineData(NavigatorModules.Steering | NavigatorModules.Motor)]
    [InlineData(NavigatorModules.Steering | NavigatorModules.Turning)]
    public void InstalledPeersUseOneFrameAndOneAcceptedPose(NavigatorModules modules)
    {
        using var context = CreateScene(false);
        using var actor = new Host(context, default, Fixed64.Quarter, modules: modules);
        Assert.Equal(modules, actor.Modules);
        bool guided = modules.HasFlag(NavigatorModules.Steering);
        bool powered = modules.HasFlag(NavigatorModules.Motor);
        bool turns = modules.HasFlag(NavigatorModules.Turning);
        int calls = 0;
        int entries = 0;
        actor.CommittedCellChanged += _ => entries++;
        if (guided)
        {
            actor.ConfigurePathRechecks(1, 0);
            Assert.Equal(NavigationGuideStatus.Success, Order());
        }
        else
        {
            Assert.Null(actor.Steering);
            Assert.Throws<InvalidOperationException>(() => Order());
            Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
        }
        if (!powered)
        {
            Assert.Null(actor.Motor);
            Assert.Throws<InvalidOperationException>(() => actor.SetLocomotionProfile(default));
            actor.SelectHostDisplacement = proposed =>
            {
                calls++;
                Assert.Throws<InvalidOperationException>(actor.Dispose);
                return guided ? proposed : Vector2d.Right * Fixed64.Quarter;
            };
        }
        if (!turns)
            Assert.Null(actor.Turning);
        for (int i = 0; i <= 4; i++)
        {
            context.Simulate();
            var facing = turns ? Vector2d.Forward : (Vector2d?)null;
            if (powered)
                actor.Simulate(new TrekRequest2D(guided ? null : Vector2d.Right, false, facing));
            else
                actor.Simulate(Fixed64.Quarter, facing);
            Assert.True(actor.HasPreparedFrame);
            Assert.Throws<InvalidOperationException>(() => actor.Simulate());
            Assert.Equal(actor.Pose.Center + Vector2d.Right * Fixed64.Quarter, actor.Request.Target.Center);
            if (!turns)
                Assert.Equal(actor.Pose.RotationRadians, actor.Request.Target.RotationRadians);
            actor.Accept(i == 0 ? actor.Pose.Center : actor.Request.Target.Center, turns ? null : Fixed64.Half);
            actor.LateSimulate();
            Assert.False(actor.HasPreparedFrame);
            Assert.Throws<InvalidOperationException>(actor.LateSimulate);
            Assert.Throws<InvalidOperationException>(() => actor.Simulate());
            Assert.Equal(i == 0 ? NavigationStepOutcome.Blocked : NavigationStepOutcome.Accepted, actor.LastStepOutcome);
            context.LateSimulate();
        }
        Assert.Equal(powered ? 0 : 5, calls);
        Assert.Equal(Vector2d.Right, actor.Pose.Center);
        Assert.Equal(Vector2d.Right * (Fixed64)4, actor.Velocity);
        Assert.Equal(2, entries);
        Assert.Equal(Cell(1, 0), actor.LastCommittedCell!.Value.Address);
        Assert.Equal(guided, actor.HasArrived);
        if (!turns)
            Assert.Equal(Fixed64.Half, actor.Pose.RotationRadians);

        NavigationGuideStatus Order() =>
            actor.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget);
    }

    [Fact]
    public void GuidedSpeedFailureLeavesTheSameLegAvailableWithoutTurning()
    {
        using var context = CreateScene(false);
        using var vehicle = new Host(context, default, Fixed64.Quarter, alternateId: true, modules: NavigatorModules.Steering);
        Assert.Throws<InvalidOperationException>(() => vehicle.SelectGuidedSpeed = (_, speed) => speed);

        using var actor = new Host(context, default, Fixed64.Quarter,
            modules: NavigatorModules.Steering | NavigatorModules.Motor);
        Assert.Equal(NavigationGuideStatus.Success,
            actor.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget));
        Step(context, actor);
        actor.SelectGuidedSpeed = (leg, speed) =>
        {
            Assert.Equal(Vector2d.Right, leg);
            Assert.Equal(TrekSpeed.Fast, speed);
            Assert.Throws<InvalidOperationException>(() => actor.SelectGuidedSpeed = null);
            Assert.Throws<InvalidOperationException>(actor.CancelGuidance);
            Assert.Throws<InvalidOperationException>(() => actor.SetGuidedTrekSpeed(TrekSpeed.Slow));
            Assert.Throws<InvalidOperationException>(() => actor.Motor!.SpeedMultiplier = Fixed64.Two);
            return TrekSpeed.FromUnitsPerSecond(-Fixed64.One);
        };
        context.Simulate();
        Assert.Throws<ArgumentException>(() => actor.Simulate());
        context.LateSimulate();
        actor.Motor!.SpeedMultiplier = Fixed64.One;
        Assert.False(actor.HasPreparedFrame);
        Assert.False(actor.Steering!.HasPreparedStep);
        Assert.Equal(default, actor.Pose.Center);

        actor.SelectGuidedSpeed = (_, _) => TrekSpeed.Moderate;
        Step(context, actor);
        Assert.Equal(Vector2d.Right * Fixed64.Eighth, actor.Pose.Center);
        actor.SelectGuidedSpeed = null;
        Assert.Null(actor.SelectGuidedSpeed);
        Step(context, actor);
        Assert.Equal(Vector2d.Right * (Fixed64.Eighth + Fixed64.Quarter), actor.Pose.Center);
    }

    [Fact]
    public void SelectionAndUnsupportedCommandsFailBeforeConsumingTheFrame()
    {
        using var context = CreateScene(false);
        Host Install(NavigatorModules modules) => new(context, Vector2d.Right, Fixed64.Quarter, modules: modules);
        Assert.Throws<ArgumentOutOfRangeException>(() => Install(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Install((NavigatorModules)9));
        using (var manual = Install(NavigatorModules.Motor))
        {
            Assert.False(manual.FaceMovement);
            Assert.Null(manual.SelectHostDisplacement);
            Assert.Null(manual.PendingTransition);
            Assert.Equal(-1, manual.MovementGroupId);
            Assert.Equal(default, manual.GuideCost);
            Assert.Throws<InvalidOperationException>(() => manual.FaceMovement = true);
            Assert.Throws<InvalidOperationException>(() => manual.SelectHostDisplacement = d => d);
            Assert.Throws<InvalidOperationException>(() => manual.Simulate(Fixed64.Zero));
            Assert.Throws<InvalidOperationException>(() => manual.Simulate(new TrekRequest2D(null, false, Vector2d.Right)));
            Assert.Throws<InvalidOperationException>(manual.CancelGuidance);
            Assert.Throws<InvalidOperationException>(() => manual.SetGuidedTrekSpeed(TrekSpeed.Slow));
            manual.Simulate();
            Assert.Throws<InvalidOperationException>(() => manual.LateSimulate(Vector2d.Right));
            manual.AbortFrameMotion();
        }

        using var vehicle = Install(NavigatorModules.Steering);
        Assert.Throws<InvalidOperationException>(() => vehicle.Simulate(Vector2d.Right));
        Assert.Throws<InvalidOperationException>(() => vehicle.Simulate(Fixed64.Zero, Vector2d.Right));
        Assert.Throws<ArgumentOutOfRangeException>(() => vehicle.Simulate(-Fixed64.One));
        vehicle.SelectHostDisplacement = _ => new Vector2d(Fixed64.MaxValue, default);
        Assert.Throws<OverflowException>(() => vehicle.Simulate());
        Assert.False(vehicle.Steering!.HasPreparedStep);
        Assert.False(vehicle.HasPreparedFrame);
        Assert.Equal(Vector2d.Right, vehicle.Facing);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void HostBrakingAndRestorePreserveTheCertifiedLeg(bool memoryPack)
    {
        using var context = CreateScene(false);
        using var vehicle = new Host(context, default, Fixed64.Quarter, modules: NavigatorModules.Steering);
        vehicle.ConfigurePathRechecks(1, 0);
        Assert.Equal(NavigationGuideStatus.Success,
            vehicle.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget));
        vehicle.SelectHostDisplacement = travel => travel * Fixed64.Quarter;
        Drive();
        Assert.Equal(Vector2d.Right * Fixed64.Quarter, vehicle.Pose.Center);
        Assert.Equal(NavigationStepOutcome.Accepted, vehicle.LastStepOutcome);
        Assert.Equal(NavigationStepOutcome.Clipped, vehicle.Steering!.LastStepOutcome);
        Assert.False(vehicle.HasArrived);
        var velocity = vehicle.Velocity;
        var checkpoint = SerializationUtility.SerializeRecord(vehicle, memoryPack);
        if (!memoryPack)
        {
            Assert.DoesNotContain("\"Motor\"", (string)checkpoint);
            Assert.DoesNotContain("\"Turning\"", (string)checkpoint);
        }
        vehicle.SelectHostDisplacement = null;
        context.Simulate();
        vehicle.Simulate(Fixed64.One);
        Reject(SerializationUtility.RemovePayloadEntry(checkpoint, memoryPack, "Center"));
        Reject(SerializationUtility.RemovePayloadEntry(checkpoint, memoryPack, "Modules"));
        Reject(SerializationUtility.SetPayloadValue(checkpoint, memoryPack, Fixed64.Pi * (Fixed64)4, "RotationRadians"));
        vehicle.Accept(vehicle.Request.Target.Center);
        vehicle.LateSimulate();
        Assert.True(vehicle.HasArrived);
        context.LateSimulate();
        vehicle.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        Assert.Equal(NavigationGuideStatus.Pending,
            vehicle.ApplyGuidedTrekRequest(Cell(0, 0), Policy.Key, PathAlgorithm.AStar, Budget));
        Assert.Equal(1, context.Guides.Scheduler.RetainedRequestCount);
        SerializationUtility.PopulateRecord(vehicle, checkpoint, memoryPack);
        Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
        Assert.Equal(Vector2d.Right * Fixed64.Quarter, vehicle.Pose.Center);
        Assert.Equal(velocity, vehicle.Velocity);
        Assert.False(vehicle.HasArrived);
        for (int i = 0; i < 5 && !vehicle.HasArrived; i++)
            Drive();
        Assert.True(vehicle.HasArrived);
        vehicle.CancelGuidance();
        Assert.Null(vehicle.GuidanceStatus);

        void Reject(object payload)
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(vehicle, payload, memoryPack));
            Assert.True(vehicle.HasPreparedFrame);
            Assert.Equal(Vector2d.Right * Fixed64.Quarter, vehicle.Pose.Center);
        }

        void Drive()
        {
            context.Simulate();
            vehicle.Simulate(Fixed64.One);
            vehicle.Accept(vehicle.Request.Target.Center);
            vehicle.LateSimulate();
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(NavigatorModules.Turning)]
    [InlineData(NavigatorModules.Motor)]
    public void UnguidedShellOwnsItsPoseAndRejectsDifferentInstallations(NavigatorModules modules)
    {
        using var context = CreateScene(false);
        object saved;
        using (var actor = new Host(context, default, Fixed64.Quarter, modules: modules))
        {
            actor.Simulate();
            actor.Accept(Vector2d.Right);
            actor.LateSimulate();
            saved = SerializationUtility.SerializeRecord(actor, false);
            Assert.DoesNotContain("\"Trek\"", (string)saved);
        }
        using (var other = new Host(context, default, Fixed64.Quarter))
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(other, saved, false));
            Assert.Equal(default, other.Pose.Center);
        }
        using var shell = new Host(context, default, Fixed64.Quarter, modules: modules);
        SerializationUtility.PopulateRecord(shell, saved, false);
        Assert.Equal(Vector2d.Right, shell.Pose.Center);
        Assert.Equal(Cell(1, 0), shell.LastCommittedCell!.Value.Address);
    }

    [Theory]
    [InlineData(NavigatorModules.Motor)]
    [InlineData(NavigatorModules.Steering)]
    [InlineData(NavigatorModules.Turning)]
    public void FailedSubmissionsAndReadsNeverSpendTheAcceptedPose(NavigatorModules modules)
    {
        using var context = CreateScene(false);
        using var host = new Host(context, default, Fixed64.Quarter, modules: modules);
        Assert.Throws<InvalidOperationException>(() => new Host(context, default, Fixed64.Quarter, modules: modules));
        if (modules != NavigatorModules.Motor)
        {
            host.SelectHostDisplacement = d => d;
            Assert.NotNull(host.SelectHostDisplacement);
        }
        host.OnSubmit = () => throw new FormatException();
        Assert.Throws<FormatException>(() => host.Simulate());
        Assert.False(host.HasPreparedFrame);
        host.OnSubmit = null;
        context.Simulate();
        host.Simulate();
        host.AbortFrameMotion();
        Assert.False(host.HasPreparedFrame);
        context.LateSimulate();
        context.Simulate();
        host.Simulate();
        host.OnRead = () => throw new FormatException();
        Assert.Throws<FormatException>(host.LateSimulate);
        Assert.False(host.HasPreparedFrame);
        context.LateSimulate();
        context.Simulate();
        host.Simulate();
        host.OnRead = null;
        context.LateSimulate();
        context.Simulate();
        Assert.Throws<InvalidOperationException>(host.LateSimulate);
        Assert.Null(host.LastCommittedCell);
        host.Simulate();
        host.Accept(Vector2d.Right);
        host.CommittedCellChanged += _ => throw new FormatException();
        Assert.Throws<FormatException>(host.LateSimulate);
        Assert.Equal(Vector2d.Right, host.Pose.Center);
        Assert.Equal(Cell(1, 0), host.LastCommittedCell!.Value.Address);
        Assert.False(host.HasPreparedFrame);
        context.LateSimulate();
    }

    [Fact]
    public void UnguidedOffMapMotionDoesNotInventAnOccupancyTicket()
    {
        using var context = CreateScene(false);
        using var host = new Host(context, default, Fixed64.Quarter, modules: NavigatorModules.Motor);
        host.Simulate();
        host.Accept(Vector2d.Right * (Fixed64)20);
        host.LateSimulate();
        Assert.Null(host.LastCommittedCell);
        Assert.Equal(Vector2d.Right * (Fixed64)20, host.Pose.Center);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void PausedTurnKeepsBothRequestsWithoutAMotorOrSteering(bool memoryPack)
    {
        using var context = CreateScene(false);
        object forged;
        using (var guided = new Host(context, default, Fixed64.Quarter, modules: NavigatorModules.Steering | NavigatorModules.Turning))
        {
            Assert.Equal(NavigationGuideStatus.Success,
                guided.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget));
            forged = SerializationUtility.SetPayloadValue(SerializationUtility.SerializeRecord(guided, memoryPack),
                memoryPack, NavigatorModules.Turning, "Modules");
        }
        using var host = new Host(context, default, Fixed64.Quarter, modules: NavigatorModules.Turning);
        var turn = host.Turning!;
        turn.Settings = TurnSettings.Immediate;
        turn.RetargetTurnDirection(default(Fixed64), Vector2d.Forward);
        turn.RequestTurnDirection(default(Fixed64), -Vector2d.Right);
        turn.CanTurn = false;
        var checkpoint = SerializationUtility.SerializeRecord(host, memoryPack);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(host, forged, memoryPack));
        Assert.True(turn.HasPendingTurn);
        turn.CancelTurn();
        turn.CanTurn = true;
        SerializationUtility.PopulateRecord(host, checkpoint, memoryPack);
        Assert.False(turn.CanTurn);
        host.Simulate();
        Assert.Throws<InvalidOperationException>(() => host.LateSimulate(Vector2d.Right));
        Assert.Equal(Fixed64.Zero, host.Request.Target.RotationRadians);
        host.Accept(default);
        host.LateSimulate();
        Assert.True(turn.HasPendingTurn);
        Assert.False(turn.TargetReached);
        turn.CanTurn = true;
        context.Simulate();
        host.Simulate();
        Assert.NotEqual(Fixed64.Zero, host.Request.Target.RotationRadians);
        host.AbortFrameMotion();
        context.LateSimulate();
    }

    [Fact]
    public void ResetReleasesScheduledHostTravelWithoutAnInstalledMotor()
    {
        using var context = CreateScene(false);
        using var host = new Host(context, default, Fixed64.Quarter, modules: NavigatorModules.Steering);
        host.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        Assert.Equal(NavigationGuideStatus.Pending,
            host.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget));
        Assert.Equal(1, context.Guides.Scheduler.RetainedRequestCount);
        host.Simulate(Fixed64.One);
        context.Reset();
        Assert.False(host.HasPreparedFrame);
        Assert.False(host.Steering!.HasPreparedStep);
        Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
        Assert.Null(host.GuidanceStatus);
        Assert.Throws<InvalidOperationException>(host.LateSimulate);
    }
}
