using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class NavMotor2DClimbTests : IDisposable, IClimbAffordanceResolver2D
{
    private const TraversalCapability All = TraversalCapability.Climb | TraversalCapability.Jump | TraversalCapability.Fly;
    private static readonly Vector2d Up = Vector2d.Forward;
    private static readonly Vector2d Right = Vector2d.Right;
    private static readonly NavigationSupport2D Floor = new(default, Up, default);
    private readonly TrailblazerWorldContext _context = TrailblazerWorldContext.CreateOwned();
    private ClimbAffordanceSnapshot2D _sample = new(ClimbAffordanceKind.Ladder, 7, 1, default, Up);
    private int _calls;
    private Action? _onSample;

    public NavMotor2DClimbTests()
    {
        _context.SetFrameRate(16);
        _context.Forces.GravityForce = (Fixed64)16;
    }
    public void Dispose() => _context.Dispose();

    bool IClimbAffordanceResolver2D.TryResolveClimbAffordance(NavigationPose2D pose, out ClimbAffordanceSnapshot2D snapshot)
    {
        ++_calls;
        _onSample?.Invoke();
        snapshot = _sample;
        return true;
    }

    private NavMotor2D Motor(Vector2d center = default, TraversalCapability capabilities = All,
        ClimbLocomotion2D? climb = null, JumpLocomotion2D? jump = null)
    {
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.SideView((Fixed64)4, (Fixed64)4))
            .WithJump(jump).WithFly().WithWater().WithClimb(climb ?? new ClimbLocomotion2D((Fixed64)4, (Fixed64)64));
        profile.Climb!.ClimbResolver = this;
        return new NavMotor2D(_context, NavigationMode2D.SideView,
            new NavigationMotionResult2D(new NavigationPose2D(center, default), NavigationSupportStatus.NoSupport),
            profile, capabilities);
    }

    [Fact]
    public void ClimbAccelerationBoundPreservesAClipJustBelowUnitSpeed()
    {
        _context.SetFrameRate(1);
        _sample = new(ClimbAffordanceKind.Ladder, 7, 1, default, Up * (Fixed64)8);
        var motor = Motor(climb: new ClimbLocomotion2D((Fixed64)4, Fixed64.One));
        var clipped = Up * (Fixed64.One - Fixed64.FromRaw(64));
        Assert.Equal(Up, Step(motor, Ascend, clipped));
        Assert.Equal(clipped + Up, Step(motor, Ascend) - clipped);
    }

    private sealed class Ledge : IClimbAffordanceResolver2D, IActiveMantleValidator2D
    {
        public ClimbAffordanceSnapshot2D Sample = new(ClimbAffordanceKind.Ledge, 7, 3, -Up, default, mantleTargetPosition: Right);
        public MantleValidationSnapshot Decision = MantleValidationSnapshot.Continue;
        public int Samples;
        public int Validations;
        public bool Available = true;
        public Action? OnValidate;
        public ActiveMantleState2D Proposal;
        public TransitState2D? Contact;

        public bool TryResolveClimbAffordance(NavigationPose2D pose, out ClimbAffordanceSnapshot2D snapshot)
        {
            Samples++;
            snapshot = Sample;
            return true;
        }

        public bool TryValidateActiveMantle(TransitState2D currentState, ActiveMantleState2D activeMantle,
            out MantleValidationSnapshot snapshot)
        {
            Validations++;
            Proposal = activeMantle;
            Contact = currentState;
            OnValidate?.Invoke();
            snapshot = Decision;
            return Available;
        }
    }

    private static ClimbLocomotion2D CheckedClimb() => new((Fixed64)4, (Fixed64)64, validateActiveMantleWithHost: true);

    [Fact]
    public void MovingObstacleCanVetoARenewedMantleBeforeTravel()
    {
        var climb = CheckedClimb();
        var motor = Motor(climb: climb);
        var ledge = new Ledge();
        climb.ClimbResolver = ledge;
        var events = new System.Collections.Generic.List<string>();
        motor.Events.OnStartMantle = () => events.Add("start");
        motor.Events.OnClimbSlip = () => events.Add("slip");
        motor.Events.OnStopClimb = () => events.Add("release");

        Step(motor, Grip);
        Assert.Equal(0, ledge.Validations);
        Step(motor, Ascend);
        Assert.Equal(Right, ledge.Proposal.MantleTargetPosition);
        Assert.Same(motor.CurrentState, ledge.Contact);
        Step(motor, Grip);
        Assert.Equal(Right * Fixed64.Half, motor.Pose.Center);

        ledge.Sample = new(ClimbAffordanceKind.Ledge, 7, 3, Right - Up, Right, faceRight: false, mantleTargetPosition: Right);
        ledge.Decision = MantleValidationSnapshot.Cancel;
        _context.Simulate();
        var request = motor.Simulate(Grip);
        Assert.Equal(motor.Pose.Center.X, request.Target.Center.X);
        Assert.True(climb.IsMantling);
        Assert.Equal(ClimbAffordanceKind.Ledge, ledge.Proposal.Kind);
        Assert.Equal(7, ledge.Proposal.AffordanceId);
        Assert.Equal(3, ledge.Proposal.Lifetime);
        Assert.Equal(Right - Up, ledge.Proposal.Bottom);
        Assert.Equal(Right, ledge.Proposal.Top);
        Assert.False(ledge.Proposal.FaceRight);
        Assert.Equal(new[] { "start" }, events);
        motor.LateSimulate(new NavigationMotionResult2D(request.Target, NavigationSupportStatus.NoSupport));
        _context.LateSimulate();
        Assert.False(climb.IsClimbing);
        Assert.Equal(new[] { "start", "slip", "release" }, events);
        Assert.Equal(4, ledge.Samples);
        Assert.Equal(3, ledge.Validations);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RetunedMantleReleasesOnMissingResolverOrValidator(bool bindResolver)
    {
        var motor = Motor();
        var ledge = new Ledge { Decision = MantleValidationSnapshot.Cancel };
        motor.Handler.Climb!.ClimbResolver = ledge;
        Step(motor, Grip);
        Step(motor, Ascend);
        Assert.True(motor.Handler.Climb.IsMantling);
        Assert.Equal(0, ledge.Validations);

        var profile = motor.Handler.Profile.WithClimb(CheckedClimb()).CreateForActor();
        var next = profile.Climb!;
        Assert.True(next.ValidateActiveMantleWithHost);
        Assert.Null(next.ClimbResolver);
        if (bindResolver)
        {
            _sample = ledge.Sample;
            next.ClimbResolver = this;
        }
        motor.SetLocomotionProfile(profile);
        Assert.Equal(Right, next.MantleTargetPosition);
        var events = new System.Collections.Generic.List<string>();
        motor.Events.OnClimbSlip = () => events.Add("slip");
        motor.Events.OnStopClimb = () => events.Add("release");
        var before = motor.Pose;
        Assert.Equal(before.Center.X, Step(motor, Grip).X);
        Assert.False(next.IsClimbing);
        Assert.Equal(new[] { "slip", "release" }, events);
    }

    [Fact]
    public void FailedValidationCannotStartAMantleEvenWithAnAllowSnapshot()
    {
        var motor = Motor(climb: CheckedClimb());
        var ledge = new Ledge { Available = false };
        motor.Handler.Climb!.ClimbResolver = ledge;
        motor.Events.OnStartMantle = () => Assert.Fail("No approval was returned.");
        Step(motor, Grip);
        Assert.Equal(Fixed64.Zero, Step(motor, Ascend).X);
        Assert.Equal(1, ledge.Validations);
        Assert.False(motor.Handler.Climb.IsClimbing);
    }

    [Fact]
    public void ThrowingValidatorKeepsTheGripAndDoesNotPublishOrCacheApproval()
    {
        var climb = CheckedClimb();
        var motor = Motor(climb: climb);
        var ledge = new Ledge();
        climb.ClimbResolver = ledge;
        Step(motor, Grip);
        int starts = 0;
        motor.Events.OnStartMantle = () => starts++;
        var failure = new InvalidOperationException("Host clearance failed.");
        ledge.OnValidate = () =>
        {
            Assert.Throws<InvalidOperationException>(() => motor.Simulate(Grip));
            Assert.Throws<InvalidOperationException>(() => motor.LateSimulate(default));
            Assert.Throws<InvalidOperationException>(motor.AbortFrameMotion);
            Assert.Throws<InvalidOperationException>(() => climb.ClimbResolver = null);
            throw failure;
        };
        _context.Simulate();
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => motor.Simulate(Ascend)));
        Assert.False(motor.HasPreparedMotion);
        Assert.True(climb.IsClimbing);
        Assert.False(climb.IsMantling);
        Assert.Throws<InvalidOperationException>(() => motor.Simulate(Ascend));
        _context.LateSimulate();

        ledge.OnValidate = null;
        _context.Simulate();
        motor.Simulate(Ascend);
        motor.AbortFrameMotion();
        _context.LateSimulate();
        Assert.Equal(0, starts);
        Assert.False(climb.IsMantling);
        Step(motor, Ascend);
        Assert.Equal(3, ledge.Validations);
        Assert.Equal(1, starts);
    }

    [Fact]
    public void TurningOverTheLipCannotTransferVerticalSpeedIntoHorizontalTravel()
    {
        var rise = Fixed64.FromFraction(1, 16);
        var climb = new ClimbLocomotion2D((Fixed64)4, (Fixed64)16, validateActiveMantleWithHost: true);
        var motor = Motor(-Up * rise, climb: climb);
        var ledge = new Ledge();
        climb.ClimbResolver = ledge;

        Assert.Equal(Vector2d.Zero, Step(motor, Ascend));
        Assert.Equal(Up, motor.Velocity);
        Assert.Equal(0, ledge.Validations);
        Assert.Equal(Right * rise, Step(motor, Ascend));
        Assert.Equal(Right, motor.Velocity);
        Assert.Equal(Right * (rise * 3), Step(motor, Grip));
        Assert.Equal(2, ledge.Validations);
    }

    [Fact]
    public void BlockedMantleRenewsClearanceWithoutAllocating()
    {
        var motor = Motor(climb: CheckedClimb());
        var ledge = new Ledge();
        motor.Handler.Climb!.ClimbResolver = ledge;
        Step(motor, Grip);
        void Block() => Step(motor, Ascend, Vector2d.Zero);
        Block();
        Assert.Equal(0, AllocationTestUtility.MeasureAllocatedBytes(Block));
        Assert.True(motor.Handler.Climb.IsMantling);
        Assert.Equal((3, 2), (ledge.Samples, ledge.Validations));
    }

    [Fact]
    public void MantleNotifiesOnceAndDistinguishesLostClearanceFromProfileRemoval()
    {
        _sample = new(ClimbAffordanceKind.Ledge, 7, 1, -Up, default, mantleTargetPosition: Right);
        var motor = Motor();
        var order = new System.Collections.Generic.List<string>();
        motor.Events.OnStartMantle = () => order.Add("mantle");
        motor.Events.OnClimbSlip = () => order.Add("slip");
        motor.Events.OnStopClimb = () => order.Add("release");
        Step(motor, Grip);
        Step(motor, Ascend, default(Vector2d));
        Step(motor, Ascend, default(Vector2d));
        _sample = default;
        Step(motor, Ascend, default(Vector2d));
        Assert.Equal(new[] { "mantle", "slip", "release" }, order);

        _sample = new(ClimbAffordanceKind.Ladder, 7, 2, default, Up);
        Step(motor, Grip);
        Assert.True(motor.Handler.Climb!.IsClimbing);
        motor.SetLocomotionProfile(motor.Handler.Profile.WithoutClimb());
        Assert.Equal(new[] { "mantle", "slip", "release", "release" }, order);
    }

    [Fact]
    public void WaterInterruptingTheFirstMantleStepReportsOnlyLossOfGrip()
    {
        _sample = new(ClimbAffordanceKind.Ledge, 7, 1, -Up, default, mantleTargetPosition: Right);
        var motor = Motor();
        var order = new System.Collections.Generic.List<string>();
        motor.Events.OnStartMantle = () => order.Add("mantle");
        motor.Events.OnClimbSlip = () => order.Add("slip");
        motor.Events.OnStopClimb = () => order.Add("release");
        Step(motor, Grip);
        Step(motor, Ascend, water: NavigationWaterContact2D.SideView(Fixed64.One));
        Assert.True(motor.IsInLiquid);
        Assert.False(motor.Handler.Climb!.IsClimbing);
        Assert.Equal(new[] { "slip", "release" }, order);
    }

    [Fact]
    public void CatchingALadderEndsTheDropWithoutClaimingALanding()
    {
        var motor = Motor();
        motor.Events.OnLandedFall = () => Assert.Fail("A grip is not a landing.");
        motor.Events.OnStopFall = _ => Assert.Fail("No drop damage on a grip.");
        Step(motor, default);
        Assert.True(motor.Handler.Fall!.IsFalling);
        Step(motor, Grip);
        Assert.True(motor.Handler.Climb!.IsClimbing);
        Step(motor, Grip, support: Floor);
        Assert.False(motor.IsGrounded);
    }

    [Fact]
    public void GrabbingALadderAfterAJumpDoesNotReportGroundContact()
    {
        var motor = Motor();
        motor.Events.OnStopJump = () => Assert.Fail("The grip replenishes Jump without touching a floor.");
        motor.RefreshSupport(new NavigationMotionResult2D(default, NavigationSupportStatus.Found, Floor));
        Step(motor, new TrekRequest2D(null, true));
        Assert.Equal(1, motor.Handler.JumpCount);
        Step(motor, Grip);
        Assert.True(motor.Handler.Climb!.IsClimbing);
        Assert.Equal(0, motor.Handler.JumpCount);
    }

    [Fact]
    public void LadderUsesClimbPresetsAndZeroPropulsionHoldsTheGrip()
    {
        var speeds = new TrekSpeeds(default, Fixed64.Two, (Fixed64)8);
        var motor = Motor(climb: ClimbLocomotion2D.WithSpeeds(speeds, (Fixed64)256));
        motor.Handler.Move.IsEnabled = false;
        motor.SpeedMultiplier = Fixed64.Half;
        Assert.Equal(default, Step(motor, Ascend.WithSpeed(TrekSpeed.Slow)));
        Assert.Equal(Up * _context.DeltaTime, Step(motor, Ascend.WithSpeed(TrekSpeed.Moderate)));
        var escort = TrekSpeed.FromUnitsPerSecond((Fixed64)6);
        Assert.Equal(Up * Fixed64.Quarter, Step(motor, Ascend.WithSpeed(escort)));
        motor.SpeedMultiplier = Fixed64.Zero;
        Assert.Equal(Up * Fixed64.Quarter, Step(motor, Ascend));
        Assert.True(motor.Handler.Climb!.IsClimbing);
    }

    [Fact]
    public void StationaryRetainsTheGripWithoutClimbing()
    {
        var motor = Motor();
        Assert.Equal(default, Step(motor, Ascend.WithSpeed(TrekSpeed.Stationary)));
        Assert.True(motor.Handler.Climb!.IsClimbing);
        Assert.True(Step(motor, Ascend).Y > Fixed64.Zero);
    }

    private TrekRequest2D Ascend => default(TrekRequest2D).WithClimb(Fixed64.One);
    private TrekRequest2D Grip => default(TrekRequest2D).WithClimb(default);

    private Vector2d Step(NavMotor2D motor, TrekRequest2D input, Vector2d? accepted = null,
        NavigationSupport2D? support = null, NavigationWaterContact2D? water = null)
    {
        _context.Simulate();
        var target = motor.Simulate(input).Target;
        motor.LateSimulate(new NavigationMotionResult2D(new NavigationPose2D(accepted ?? target.Center, default),
            support.HasValue ? NavigationSupportStatus.Found : NavigationSupportStatus.NoSupport, support, water));
        _context.LateSimulate();
        return target.Center;
    }

    [Fact]
    public void OnlyAnAdmittedGripCanOverrideHostFacing()
    {
        var motor = Motor();
        _sample = default;
        _onSample = () => Assert.Throws<InvalidOperationException>(() => motor.LateSimulate(default, -Right));
        Step(motor, Ascend);
        Assert.Equal(Right, motor.Facing);
        Assert.Null(motor.PreparedGripFacing);

        _onSample = null;
        _sample = new(ClimbAffordanceKind.Ladder, 7, 1, motor.Pose.Center, motor.Pose.Center + Up, faceRight: false);
        _context.Simulate();
        var motion = motor.Simulate(Ascend);
        Assert.Equal(-Right, motor.PreparedGripFacing);
        var resolved = new NavigationMotionResult2D(motion.Target, NavigationSupportStatus.NoSupport);
        motor.LateSimulate(resolved, Right);
        Assert.Equal(-Right, motor.Facing);
        Assert.Null(motor.PreparedGripFacing);
        _context.LateSimulate();
    }

    [Fact]
    public void InvalidGeometryCannotBecomeAnAttachment()
    {
        Assert.Throws<ArgumentException>(() => new ClimbAffordanceSnapshot2D(ClimbAffordanceKind.Surface, 1, 1, default, Up));
        Assert.Throws<ArgumentException>(() => new ClimbAffordanceSnapshot2D(ClimbAffordanceKind.Ladder, 1, -1, default, Up));
        Assert.Throws<ArgumentException>(() => new ClimbAffordanceSnapshot2D(ClimbAffordanceKind.Ladder, 1, 1, default, Right));
        Assert.Throws<ArgumentException>(() => new ClimbAffordanceSnapshot2D(ClimbAffordanceKind.Ladder, 1, 1, Up, default));
        Assert.Throws<ArgumentException>(() => new ClimbAffordanceSnapshot2D(ClimbAffordanceKind.Ladder, 1, 1, default, Up,
            mantleTargetPosition: Right));
        _sample = default;
        var motor = Motor();
        Step(motor, Ascend);
        Assert.False(motor.Handler.Climb!.IsClimbing);
    }

    [Fact]
    public void ReachIncludesTheFiniteAxisAndItsEndCapsOnly()
    {
        foreach (var origin in new[] { Right * Fixed64.Half, -Up * Fixed64.Half, Up + Up * Fixed64.Half })
        {
            var motor = Motor(origin);
            Assert.Equal(origin, Step(motor, Grip));
            Assert.True(motor.Handler.Climb!.IsClimbing);
            var outside = Motor(origin + Vector2d.Sign(origin) * Fixed64.MinIncrement);
            Step(outside, Grip);
            Assert.False(outside.Handler.Climb!.IsClimbing);
        }
    }

    [Fact]
    public void EndCapAdmissionDoesNotReverseTheRequestedDirection()
    {
        _sample = new(ClimbAffordanceKind.Ladder, 7, 1, default, Up, allowDescent: false);
        var above = Up + Up * Fixed64.Quarter;
        Assert.Equal(above, Step(Motor(above), Ascend));
        _sample = new(ClimbAffordanceKind.Ladder, 7, 1, default, Up);
        var below = -Up * Fixed64.Quarter;
        Assert.Equal(below, Step(Motor(below), default(TrekRequest2D).WithClimb(-Fixed64.One)));
    }

    [Fact]
    public void InclinedTravelUsesAcceptedAccelerationStopsAtBothEndsAndHonorsDescent()
    {
        var top = new Vector2d((Fixed64)3, (Fixed64)4) * Fixed64.FromFraction(1, 16);
        _sample = new(ClimbAffordanceKind.Ladder, 7, 1, default, top, faceRight: false);
        var motor = Motor();
        Assert.Equal(top * Fixed64.FromFraction(4, 5), Step(motor, Ascend, Vector2d.Zero));
        Assert.True(motor.Handler.Climb!.IsClimbing);
        Assert.Equal(-Right, motor.Facing);
        Assert.Equal(Vector2d.Zero, motor.Velocity);
        var first = Step(motor, Ascend.WithClimb(Fixed64.Half));
        Assert.True(first.Y > first.X && first.X > Fixed64.Zero);
        Assert.Equal(top, Step(motor, Ascend));
        Assert.Equal(top, Step(motor, Ascend));
        var down = default(TrekRequest2D).WithClimb(-Fixed64.One);
        _sample = new(ClimbAffordanceKind.Ladder, 7, 1, default, top, canStartClimb: false, allowDescent: false);
        Assert.Equal(top, Step(motor, down));
        _sample = new(ClimbAffordanceKind.Ladder, 7, 1, default, top);
        Assert.True(Step(motor, down).Y < top.Y);
        Assert.Equal(Vector2d.Zero, Step(motor, down));
        Assert.Equal(Vector2d.Zero, Step(motor, down));
        Step(motor, Ascend, Right);
        Assert.False(motor.Handler.Climb.IsClimbing);
        Assert.Equal(Right, motor.Pose.Center);
    }

    [Fact]
    public void AcceptedRoundingOnAZeroToleranceInclineCannotDropTheGrip()
    {
        var top = Right + Up * Fixed64.Two;
        _sample = new(ClimbAffordanceKind.Ladder, 7, 1, default, top);
        var motor = Motor(climb: new ClimbLocomotion2D((Fixed64)4, (Fixed64)128, Fixed64.Zero));
        for (int i = 0; i < 10; ++i)
        {
            Step(motor, Ascend);
            Assert.True(motor.Handler.Climb!.IsClimbing);
        }
        Assert.Equal(top, motor.Pose.Center);
    }

    [Fact]
    public void SidewaysCorrectionCannotKeepARejectedJumpAttached()
    {
        var motor = Motor(jump: JumpLocomotion2D.Default);
        Step(motor, Grip);
        Step(motor, new TrekRequest2D(null, true).WithClimb(default), Right);
        Assert.False(motor.Handler.Climb!.IsClimbing);
        Assert.False(motor.Handler.IsCoolingDown);
    }

    [Fact]
    public void GripRequiresAnUnbrokenHostIdentityAndPermission()
    {
        foreach (var replacement in new ClimbAffordanceSnapshot2D[]
        {
            new(ClimbAffordanceKind.Ladder, 8, 1, default, Up),
            new(ClimbAffordanceKind.Ladder, 7, 2, default, Up),
            new(ClimbAffordanceKind.Ledge, 7, 1, default, Up),
            new(ClimbAffordanceKind.Ladder, 7, 1, default, Up, canContinueClimb: false)
        })
        {
            _sample = new(ClimbAffordanceKind.Ladder, 7, 1, default, Up);
            var motor = Motor();
            Step(motor, Grip);
            _sample = replacement;
            Assert.True(Step(motor, Ascend).Y < Fixed64.Zero);
            Assert.False(motor.Handler.Climb!.IsClimbing);
            Assert.True(motor.Handler.Fall!.IsFalling);
        }
    }

    [Fact]
    public void AdmissionRunsBetweenLiquidResponseAndFlightAndRequiresBodyAndModule()
    {
        var input = Ascend.WithFlight(default, true);
        Step(Motor(capabilities: TraversalCapability.Fly), input);
        var disabled = Motor();
        disabled.Handler.Climb!.IsEnabled = false;
        Step(disabled, input);
        Step(Motor(climb: new ClimbLocomotion2D(Fixed64.One, Fixed64.One, canClimb: false)), input);
        var unbound = Motor();
        unbound.Handler.Climb!.ClimbResolver = null;
        Step(unbound, input);
        unbound.SetLocomotionProfile(unbound.Handler.Profile.WithoutClimb());
        Step(unbound, input);
        Assert.Equal(0, _calls);
        var motor = Motor();
        Step(motor, input, support: Floor);
        Assert.True(motor.Handler.Climb!.IsClimbing);
        Assert.False(motor.IsGrounded);
        Assert.False(motor.Handler.Fly!.IsFlying);
        var wet = NavigationWaterContact2D.SideView(Up.Y);
        Step(motor, input, water: wet);
        Assert.False(motor.Handler.Climb.IsClimbing);
        Step(motor, input);
        Assert.Equal(2, _calls);
        _sample = default;
        Step(motor, input);
        Assert.True(motor.Handler.Fly.IsFlying);
    }

    [Fact]
    public void ProbeCannotMutateAcceptedStateAndAbortingAGrabPublishesNothing()
    {
        var motor = Motor();
        _onSample = () => Assert.Throws<InvalidOperationException>(() => motor.AbortFrameMotion());
        _context.Simulate();
        motor.Simulate(Ascend);
        motor.AbortFrameMotion();
        _context.LateSimulate();
        Assert.False(motor.Handler.Climb!.IsClimbing);
        Assert.Equal(Vector2d.Zero, motor.Pose.Center);
        Step(motor, Grip);
        Assert.True(motor.Handler.Climb.IsClimbing);
    }

    [Fact]
    public void ClockResetRequiresANewGrabEvenWhenTheHostRenewsTheSameLedge()
    {
        var motor = Motor();
        _sample = new(ClimbAffordanceKind.Ledge, 1, 1, -Up, default, mantleTargetPosition: Right);
        Step(motor, Grip);
        Step(motor, Ascend);
        Assert.True(motor.Handler.Climb!.IsMantling);
        _context.Reset();
        _sample = new(ClimbAffordanceKind.Ledge, 1, 1, -Up, default, canStartClimb: false, mantleTargetPosition: Right);
        var position = motor.Pose.Center;
        var next = Step(motor, Ascend);
        Assert.False(motor.Handler.Climb.IsClimbing);
        Assert.Equal(position.X, next.X);
        Assert.True(next.Y < position.Y);
    }

    [Fact]
    public void ClimbRejectsUnrepresentableTravelBeforeSubmission()
    {
        var far = new Vector2d(Fixed64.MaxValue, Fixed64.MaxValue);
        _sample = new(ClimbAffordanceKind.Ladder, 7, 1, default, far);
        var motor = Motor();
        _context.Simulate();
        Assert.Throws<OverflowException>(() => motor.Simulate(Ascend));
        Assert.False(motor.HasPreparedMotion);
        _context.LateSimulate();
        _sample = new(ClimbAffordanceKind.Ladder, 7, 1, -Up, far);
        motor = Motor(-Up);
        _context.Simulate();
        Assert.Throws<OverflowException>(() => motor.Simulate(Ascend));
        _context.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DetachNeedsAPermittedAcceptedLaunchAndRetainsTheClippedImpulse(bool horizontal)
    {
        var motor = Motor(jump: new JumpLocomotion2D(Fixed64.One, Fixed64.One, horizontal ? Fixed64.One : Fixed64.Half));
        var jump = new TrekRequest2D(null, true).WithClimb(default);
        var order = new System.Collections.Generic.List<string>();
        motor.Events.OnStartClimb = grip =>
        {
            Assert.Equal(_sample, grip);
            Assert.True(motor.Handler.Climb!.IsClimbing);
            order.Add("grip");
        };
        motor.Events.OnStopClimb = () => order.Add("release");
        motor.Events.OnStartJump = _ => order.Add("jump");
        Assert.Equal(Vector2d.Zero, Step(motor, jump));
        _sample = new(ClimbAffordanceKind.Ladder, 7, 1, default, Up, allowDetachJump: false);
        Assert.Equal(Vector2d.Zero, Step(motor, jump));
        _sample = new(ClimbAffordanceKind.Ladder, 7, 1, default, Up);
        var requested = Step(motor, jump, Vector2d.Zero);
        Assert.True(requested.X < Fixed64.Zero);
        Assert.Equal(horizontal, requested.Y == Fixed64.Zero);
        Assert.True(motor.Handler.Climb!.IsClimbing);
        Assert.False(motor.Handler.IsCoolingDown);
        Assert.False(motor.Handler.IsHoldingJump);
        var clipped = requested * Fixed64.Half;
        Assert.Equal(new[] { "grip" }, order);
        Assert.Equal(requested, Step(motor, jump, clipped));
        Assert.Equal(new[] { "grip", "release", "jump" }, order);
        Assert.False(motor.Handler.Climb.IsClimbing);
        Assert.True(motor.Handler.IsCoolingDown);
        Assert.Equal(!horizontal, motor.Handler.IsHoldingJump);
        Assert.True(motor.Handler.Jump!.FrameJumpDirection.X < Fixed64.Zero);
        var next = Step(motor, default);
        Assert.True((next.X - clipped.X - clipped.X).Abs() <= Fixed64.MinIncrement);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DetachOnlySpendsTheImpulseThatFitsInTheStep(bool roundsAway)
    {
        _context.Forces.GravityForce = Fixed64.One;
        var settings = NavigationMotorSettings2D.SideView(default,
            roundsAway ? Fixed64.MinIncrement : Fixed64.MinIncrement * (Fixed64)16);
        var jump = new JumpLocomotion2D(default, Fixed64.One, roundsAway ? Fixed64.One : Fixed64.FromFraction(3, 4));
        var profile = new LocomotionProfile2D(settings).WithJump(jump).WithClimb();
        profile.Climb!.ClimbResolver = this;
        var motor = new NavMotor2D(_context, NavigationMode2D.SideView,
            new NavigationMotionResult2D(default, NavigationSupportStatus.NoSupport), profile, All);
        Step(motor, Grip);
        var requested = Step(motor, new TrekRequest2D(null, true).WithClimb(default), -Right * Fixed64.MinIncrement);
        Assert.Equal(roundsAway ? default : -Right * Fixed64.MinIncrement, requested);
        Assert.Equal(!roundsAway, jump.IsCoolingDown);
        Assert.False(jump.IsHoldingJump);
        Assert.False(profile.Climb.IsClimbing);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void HorizontalDetachRestoresOutwardDriftWithoutGrantingHold(bool memoryPack)
    {
        var jump = new JumpLocomotion2D(Fixed64.One, Fixed64.One, Fixed64.One);
        var motor = Motor(jump: jump);
        Step(motor, Grip);
        Step(motor, new TrekRequest2D(null, true).WithClimb(default));
        var saved = SerializationUtility.SerializeRecord(motor, memoryPack);
        var next = Step(motor, default);
        SerializationUtility.PopulateRecord(motor, saved, memoryPack);
        Assert.True(jump.IsCoolingDown);
        Assert.Equal(-Right, jump.FrameJumpDirection);
        Assert.Equal(next, Step(motor, default(TrekRequest2D).WithJumpHeld()));

        var held = Motor(jump: JumpLocomotion2D.Default);
        Step(held, Grip);
        Step(held, new TrekRequest2D(null, true).WithClimb(default));
        Assert.True(held.Handler.IsHoldingJump);
        var malformed = SerializationUtility.SetPayloadValue(SerializationUtility.SerializeRecord(held, memoryPack),
            memoryPack, -Right, "Jump", "FrameJumpDirection");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(held, malformed, memoryPack));
    }

    [Fact]
    public void SettingsOnlyDetachIsUprightAndBlockJumpHoldsTheGrip()
    {
        var motor = Motor();
        Step(motor, Grip);
        Assert.Equal(default, Step(motor, new TrekRequest2D(null, true, blockJump: true).WithClimb(default)));
        Assert.Equal(Up * Fixed64.Quarter, Step(motor, new TrekRequest2D(null, true).WithClimb(default)));
        Assert.False(motor.Handler.Climb!.IsClimbing);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PartialMantleCannotFollowChangedOrMissingClearance(bool missing)
    {
        _sample = new(ClimbAffordanceKind.Ledge, 1, 1, -Up, default, mantleTargetPosition: Right);
        var motor = Motor();
        Step(motor, Ascend);
        Assert.False(motor.Handler.Climb!.IsMantling);
        Step(motor, Ascend, Right * Fixed64.FromFraction(1, 8));
        Assert.True(motor.Handler.Climb.IsMantling);
        _sample = new(ClimbAffordanceKind.Ledge, 1, 1, -Up, default, mantleTargetPosition: missing ? null : Up);
        var target = Step(motor, Ascend);
        Assert.True(target.Y < Fixed64.Zero);
        Assert.Equal(motor.Pose.Center.X, Fixed64.FromFraction(1, 8));
        Assert.False(motor.Handler.Climb.IsClimbing);
    }

    [Fact]
    public void BlockedMantleWaitsForTheExactSupportedExit()
    {
        var exit = Right * Fixed64.Quarter;
        var motor = Motor();
        motor.Events.OnLandedFall = () => Assert.Fail("A mantle exit is not a fall landing.");
        _sample = new(ClimbAffordanceKind.Ledge, 1, 1, -Up, default);
        Step(motor, Grip);
        Step(motor, Ascend);
        Assert.False(motor.Handler.Climb!.IsMantling);
        _sample = new(ClimbAffordanceKind.Ledge, 1, 1, -Up, default, mantleTargetPosition: exit);
        Assert.Equal(exit, Step(motor, Ascend, Vector2d.Zero, Floor));
        Assert.True(motor.Handler.Climb.IsMantling);
        Assert.False(motor.IsGrounded);
        var original = motor.Handler.Profile;
        var paused = new ClimbLocomotion2D(default, (Fixed64)64) { ClimbResolver = this };
        motor.SetLocomotionProfile(original.WithClimb(paused));
        Assert.Equal(Vector2d.Zero, Step(motor, Grip));
        Assert.True(paused.IsMantling);
        motor.SetLocomotionProfile(original);
        motor.SpeedMultiplier = Fixed64.Zero;
        Assert.Equal(exit, Step(motor, Grip));
        Assert.True(motor.Handler.Climb.IsMantling);
        Assert.Equal(exit, Step(motor, Grip, support: Floor));
        Assert.False(motor.Handler.Climb.IsClimbing);
        Assert.True(motor.IsGrounded);
    }
}
