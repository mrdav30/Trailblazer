using System;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

[Collection("TrailblazerCollection")]
public class SlideLocomotionTests : IDisposable
{
    public void Dispose()
    {
        TestWorld.Reset();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void Given_ScoutOnSteepSlope_When_Moving_Then_ShouldSlideDown()
    {
        // Arrange
        var platform = MockMotorAgentTestFactory.CreatePlatformTransform(
            startPosition: Vector3d.Zero,
            platformRotation: FixedQuaternion.FromAxisAngle(Vector3d.Right * Fixed64.Half, (Fixed64)0.85)
        );

        var scout = MockMotorAgentTestFactory.CreatePlatformAgent(
            startPosition: Vector3d.Zero,
            platformMatrix: platform,
            surfaceNormal: platform.Up
        );
        var slide = TestRequire.NotNull(TestRequire.NotNull(scout.Motor).Handler.Slide);

        TrekRequest frameRequest = new()
        {
            Origin = scout.Position,
            Rotation = scout.Rotation,
            Direction = Vector3d.Forward,
            Speed = TrekSpeed.Slow
        };

        // Act
        scout.Motor.Simulate(frameRequest, out _, out _, out _);
        scout.Motor.LateSimulate(scout.Position, scout.LastPosition, scout.Rotation, scout.FrameCondition, scout.GetFootPosition());

        // Assert
        slide.IsSliding.Should().BeTrue();
    }

    [Fact]
    public void Given_ShallowSlope_When_ScoutMovesOntoIt_Then_ShouldNotSlide()
    {
        // Arrange
        var platform = MockMotorAgentTestFactory.CreatePlatformTransform(
            startPosition: Vector3d.Zero,
            platformRotation: FixedQuaternion.FromAxisAngle(Vector3d.Forward, FixedMath.Atan(Fixed64.FromRaw(0x08000000L)))
        );

        var scout = MockMotorAgentTestFactory.CreatePlatformAgent(
            startPosition: Vector3d.Zero,
            platformMatrix: platform,
            surfaceNormal: platform.Up
        );
        var slide = TestRequire.NotNull(TestRequire.NotNull(scout.Motor).Handler.Slide);

        TrekRequest frameRequest = new()
        {
            Origin = scout.Position,
            Rotation = scout.Rotation,
            Direction = Vector3d.Forward,
            Speed = TrekSpeed.Slow
        };

        // Act
        scout.Motor.Simulate(frameRequest, out _, out _, out _);

        // Assert
        slide.IsSliding.Should().BeFalse();
    }


    [Fact]
    public void Given_ScoutOnSteepSlope_When_NoInput_Then_ShouldStillSlide()
    {
        var slopeAngle = FixedMath.DegToRad((Fixed64)60);
        var platform = MockMotorAgentTestFactory.CreatePlatformTransform(
            platformRotation: FixedQuaternion.FromEulerAngles(slopeAngle, Fixed64.Zero, Fixed64.Zero)
        );

        var scout = MockMotorAgentTestFactory.CreatePlatformAgent(
            platformMatrix: platform,
            surfaceNormal: platform.Up);
        var slide = TestRequire.NotNull(TestRequire.NotNull(scout.Motor).Handler.Slide);

        // No movement input
        for (int i = 0; i < 3; i++)
        {
            TestWorld.Context.Simulate();
            scout.Simulate();
        }

        slide.IsSliding.Should().BeTrue();
        scout.Motor.Handler.Move.FrameVelocity.Magnitude.Should().BeGreaterThan(Fixed64.Zero);
    }

    [Theory]
    [InlineData(0, 0, 30)]
    [InlineData(-1, 0, 15)]
    [InlineData(1, 0, 45)]
    [InlineData(0, 1, 15)]
    [InlineData(0, 2, 10)]
    public void SpatialSlide_TargetsTheDownhillTangent(int input, int friction, int speed)
    {
        var slope = Ramp(friction);
        var motor = CreateMotor(slope);
        var direction = Vector3d.Right * (Fixed64)input;
        var velocity = Step(motor, direction, slope);
        var tangent = new Vector3d(Fixed64.FromFraction(3, 5), -Fixed64.FromFraction(4, 5), Fixed64.Zero);

        Assert.True(motor.Handler.Slide!.IsSliding);
        // At 16 Hz the first step can gain at most 32 units/s.
        AssertVelocity(tangent * (Fixed64)Math.Min(speed, 32), velocity);
        AssertVelocity(tangent * (Fixed64)speed, Step(motor, direction, slope));
    }

    [Fact]
    public void SpatialSlide_LosesSteeringOnSupportLoss()
    {
        var motor = CreateMotor(Ramp());
        var air = new TrekCondition { Medium = TraversalMedium.Gas };
        Step(motor, Vector3d.Zero, air);
        Assert.False(motor.Handler.Slide!.IsSliding);

        // A stale transient (for example, from an older save) cannot override air support.
        motor.Handler.Slide.IsSliding = true;
        motor.Handler.Move.IsEnabled = false;
        var velocity = Step(motor, Vector3d.Right, air);
        Assert.False(motor.Handler.Slide.IsSliding);
        Assert.Equal(Fixed64.Zero, velocity.X);
        Assert.True(velocity.Y < Fixed64.Zero);
    }

    [Fact]
    public void SpatialSlide_SeparatesLateralSteeringAndHorizontalPlatformTransfer()
    {
        var slope = Ramp(1);
        var motor = CreateMotor(slope);
        motor.Handler.Slide!.SidewaysControl = Fixed64.Half;
        motor.Handler.Platform.MovementTransfer = MotionTransfer.PermaTransfer;
        motor.Handler.Platform.FramePlatformVelocity = Vector3d.Forward + Vector3d.Up;

        var velocity = Step(motor, Vector3d.Forward, slope);
        AssertVelocity(new Vector3d((Fixed64)9, (Fixed64)(-12), Fixed64.FromFraction(17, 2)), velocity);
        motor.Handler.Move.IsEnabled = false;
        AssertVelocity(new Vector3d(9, -12, 0), Step(motor, Vector3d.Left, slope));
    }

    [Fact]
    public void SpatialSlide_FullBrakingStopsAndResyncRejectsWallsAndFlatGround()
    {
        var slope = Ramp();
        var motor = CreateMotor(slope);
        motor.Handler.Slide!.SpeedControl = Fixed64.One;
        Assert.Equal(Vector3d.Zero, Step(motor, Vector3d.Left, slope));
        Assert.True(motor.Handler.Slide.IsSliding);

        var wall = Ramp();
        wall.GroundState = new GroundCondition { SurfaceNormal = Vector3d.Right };
        motor.SyncTraversalState(wall);
        Assert.False(motor.Handler.Slide.IsSliding);

        motor.Handler.Move.SlopeLimit = Fixed64.Zero;
        var flat = Ramp();
        flat.GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up };
        Assert.True(Step(motor, Vector3d.Zero, flat).Y < Fixed64.Zero);
        Assert.False(motor.Handler.Slide.IsSliding);
        Assert.True(Step(motor, Vector3d.Zero, flat).Y < Fixed64.Zero);
    }

    [Fact]
    public void SlowingSlideControlKeepsTheFullPassiveDescent()
    {
        var slope = Ramp();
        var motor = CreateMotor(slope);
        var slide = motor.Handler.Slide!;
        slide.SlidingSpeed = (Fixed64)5;
        slide.SpeedControl = Fixed64.Half;
        motor.SpeedMultiplier = Fixed64.Zero;
        AssertVelocity(new Vector3d(3, -4, 0), Step(motor, Vector3d.Right, slope));
        motor.SpeedMultiplier = Fixed64.Half;
        AssertVelocity(new Vector3d(Fixed64.FromFraction(15, 4), (Fixed64)(-5), default), Step(motor, Vector3d.Right, slope));
        motor.SpeedMultiplier = Fixed64.Two;
        AssertVelocity(new Vector3d(Fixed64.FromFraction(9, 2), (Fixed64)(-6), default), Step(motor, Vector3d.Right, slope));
        motor.Handler.Move.Speeds = default;
        AssertVelocity(new Vector3d(3, -4, 0), Step(motor, Vector3d.Right, slope));
    }

    [Fact]
    public void SpatialSlide_OverflowDoesNotLeaveAPendingTraversal()
    {
        var slope = Ramp();
        var motor = CreateMotor(slope);
        motor.Handler.Slide!.SlidingSpeed = Fixed64.MaxValue;
        TestWorld.Context.Simulate();
        var request = new TrekRequest { Direction = Vector3d.Right, Speed = TrekSpeed.Fast };
        Assert.Throws<OverflowException>(() => motor.Simulate(request, out _, out _, out _));
        Assert.False(motor.TraversalInProgress);
        TestWorld.Context.LateSimulate();
        motor.Handler.Slide.SlidingSpeed = SlideLocomotion.DefaultSlidingSpeed;
        Assert.True(Step(motor, Vector3d.Right, slope).X > Fixed64.Zero);
    }

    [Fact]
    public void SpatialSlide_UsesTheRampHeadingAndIgnoresVerticalIntent()
    {
        var slope = Ramp();
        slope.GroundState = new GroundCondition { SurfaceNormal = new Vector3d(0, 3, -4) };
        var motor = CreateMotor(slope);
        motor.Handler.Slide!.SpeedControl = (Fixed64)2;
        Assert.Equal(Vector3d.Zero, Step(motor, Vector3d.Forward, slope));
        AssertVelocity(new Vector3d(0, -24, -18), Step(motor, Vector3d.Up, slope));
    }

    [Fact]
    public void SpatialSlide_SelectsTheAcceptedRampAfterFlightEnds()
    {
        var motor = CreateMotor(new TrekCondition { Medium = TraversalMedium.Gas });
        TestWorld.Context.Simulate();
        var request = new TrekRequest { IsRequestingFlight = true, Rotation = FixedQuaternion.Identity };
        Assert.True(motor.Simulate(request, out _, out _, out _));
        Assert.True(motor.HasPendingFlight);
        Assert.False(motor.IsFlying);
        motor.LateSimulate(Vector3d.Zero, Vector3d.Zero, FixedQuaternion.Identity, Ramp());
        TestWorld.Context.LateSimulate();
        Assert.False(motor.IsFlying);
        Assert.True(motor.Handler.Slide!.IsSliding);
    }

    [Fact]
    public void SpatialSlide_AcceptingFlatGroundEndsFallBeforeTheNextJump()
    {
        var slope = Ramp();
        var motor = CreateMotor(slope);
        Step(motor, Vector3d.Zero, slope);
        Assert.True(motor.IsFalling);

        var flat = Ramp();
        flat.GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up };
        Step(motor, Vector3d.Zero, flat);
        Assert.False(motor.Handler.Slide!.IsSliding);
        Assert.False(motor.IsFalling);

        // Even a host that disallows every incline can jump on a flat landing.
        motor.Handler.Move.SlopeLimit = Fixed64.Zero;
        Assert.False(motor.IsTooSteep(Fixed64.Zero));
        TestWorld.Context.Simulate();
        var jump = new TrekRequest { IsRequestingJump = true, Rotation = FixedQuaternion.Identity };
        Assert.True(motor.Simulate(jump, out var delta, out _, out _));
        Assert.True(delta.Y > Fixed64.Zero);
        motor.LateSimulate(delta, Vector3d.Zero, jump.Rotation, new TrekCondition { Medium = TraversalMedium.Gas });
        TestWorld.Context.LateSimulate();
    }

    private static TrekCondition Ramp(int friction = 0) => new()
    {
        Medium = TraversalMedium.Solid,
        GroundState = new GroundCondition
        {
            SurfaceNormal = new Vector3d(Fixed64.FromFraction(4, 5), Fixed64.FromFraction(3, 5), Fixed64.Zero),
            SurfaceFriction = (Fixed64)friction
        }
    };

    private static NavMotor CreateMotor(TrekCondition slope)
    {
        TestWorld.Context.SetFrameRate(16);
        var motor = new NavMotor(TestWorld.Context, slope);
        motor.Handler.Move.MaxGroundAcceleration = motor.Handler.Move.MaxAirAcceleration = (Fixed64)512;
        motor.Handler.Forces.GravityForce = (Fixed64)16;
        return motor;
    }

    private static Vector3d Step(NavMotor motor, Vector3d direction, TrekCondition accepted)
    {
        TestWorld.Context.Simulate();
        var request = new TrekRequest
        {
            Direction = direction,
            Speed = direction == Vector3d.Zero ? TrekSpeed.Stationary : TrekSpeed.Fast,
            Rotation = FixedQuaternion.Identity
        };
        Assert.True(motor.Simulate(request, out var displacement, out var carry, out _));
        motor.LateSimulate(displacement + carry, Vector3d.Zero, FixedQuaternion.Identity, accepted);
        TestWorld.Context.LateSimulate();
        return motor.Handler.Move.FrameVelocity;
    }

    private static void AssertVelocity(Vector3d expected, Vector3d actual) =>
        Assert.True((actual - expected).Magnitude <= Fixed64.Epsilon, $"Expected {expected}, got {actual}.");

    [Fact]
    public void Given_ScoutOnHighFrictionDownSlope_When_Sliding_Then_ShouldSlideSlowerThanLowFriction()
    {
        var slopeAngle = FixedMath.DegToRad((Fixed64)50);
        var platform = MockMotorAgentTestFactory.CreatePlatformTransform(platformRotation: FixedQuaternion.FromEulerAngles(slopeAngle, Fixed64.Zero, Fixed64.Zero));

        var lowFrictionScout = MockMotorAgentTestFactory.CreatePlatformAgent(
            platformMatrix: platform,
            surfaceFriction: Fixed64.Zero,
            surfaceNormal: platform.Up);
        var highFrictionScout = MockMotorAgentTestFactory.CreatePlatformAgent(
            platformMatrix: platform,
            surfaceFriction: Fixed64.One,
            surfaceNormal: platform.Up);
        var lowSlide = TestRequire.NotNull(TestRequire.NotNull(lowFrictionScout.Motor).Handler.Slide);
        var highSlide = TestRequire.NotNull(TestRequire.NotNull(highFrictionScout.Motor).Handler.Slide);

        // Reach both material targets before comparing them, beyond the acceleration ramp.
        lowFrictionScout.Motor.Handler.Move.MaxGroundAcceleration = (Fixed64)1024;
        highFrictionScout.Motor.Handler.Move.MaxGroundAcceleration = (Fixed64)1024;
        for (int i = 0; i < 5; i++)
        {
            TestWorld.Context.Simulate();

            lowFrictionScout.Simulate();
            highFrictionScout.Simulate();
        }

        var low = lowFrictionScout.Motor.Handler.Move.FrameVelocity.Magnitude;
        var high = highFrictionScout.Motor.Handler.Move.FrameVelocity.Magnitude;

        lowSlide.IsSliding.Should().BeTrue();
        highSlide.IsSliding.Should().BeTrue();

        high.Should().BeLessThan(low);
    }

    [Fact]
    public void Given_ScoutStartsSliding_When_SlopeBecomesShallow_Then_ShouldStopSliding()
    {
        var steepSlope = FixedMath.DegToRad((Fixed64)60);
        var shallowSlope = FixedMath.DegToRad((Fixed64)10);

        // Start on steep slope
        var platform = MockMotorAgentTestFactory.CreatePlatformTransform(
            platformRotation: FixedQuaternion.FromEulerAngles(steepSlope, Fixed64.Zero, Fixed64.Zero)
        );

        var scout = MockMotorAgentTestFactory.CreatePlatformAgent(
            platformMatrix: platform,
            surfaceNormal: platform.Up);
        var slide = TestRequire.NotNull(TestRequire.NotNull(scout.Motor).Handler.Slide);
        scout.Motor.Handler.Move.SlopeLimit = (Fixed64)45;

        // Simulate sliding for a few frames
        for (int i = 0; i < 3; i++)
        {
            TestWorld.Context.Simulate();
            scout.Simulate();
        }

        slide.IsSliding.Should().BeTrue();

        GroundCondition shallowSlopeSurface = new()
        {
            Platform = new PlatformSnapshot(1, Fixed4x4.CreateRotation(FixedQuaternion.FromEulerAngles(shallowSlope, Fixed64.Zero, Fixed64.Zero))),
            SurfaceNormal = Fixed4x4.CreateRotation(
                FixedQuaternion.FromEulerAngles(shallowSlope, Fixed64.Zero, Fixed64.Zero)).Up
        };

        // Flatten slope
        scout.FrameCondition.Medium = TraversalMedium.Solid;
        scout.FrameCondition.GroundState = shallowSlopeSurface;

        for (int i = 0; i < 3; i++)
        {
            TestWorld.Context.Simulate();
            scout.Simulate();
        }

        slide.IsSliding.Should().BeFalse();
    }

    [Fact]
    public void Given_ScoutSliding_When_SidewaysInput_Then_ShouldInfluenceDirection()
    {
        var slopeAngle = FixedMath.DegToRad((Fixed64)60);
        var platform = MockMotorAgentTestFactory.CreatePlatformTransform(
            platformRotation: FixedQuaternion.FromEulerAngles(slopeAngle, Fixed64.Zero, Fixed64.Zero)
        );

        var scout = MockMotorAgentTestFactory.CreatePlatformAgent(
            platformMatrix: platform,
            surfaceNormal: platform.Up);
        var slide = TestRequire.NotNull(TestRequire.NotNull(scout.Motor).Handler.Slide);
        scout.Motor.Handler.Move.SlopeLimit = (Fixed64)45;
        slide.SidewaysControl = (Fixed64)1;

        for (int i = 0; i < 3; i++)
        {
            TestWorld.Context.Simulate();
            scout.FrameRequest.Direction = Vector3d.Right;
            scout.FrameRequest.Speed = TrekSpeed.Slow;
            scout.Simulate();
        }

        slide.IsSliding.Should().BeTrue();

        var velocity = scout.Motor.Handler.Move.FrameVelocity;
        velocity.X.Should().NotBe(Fixed64.Zero, "Sideways input should influence sliding direction");
    }

    [Fact]
    public void Given_ScoutFallsOntoSteepSlope_When_Lands_Then_ShouldStartSliding()
    {
        var slopeAngle = FixedMath.DegToRad((Fixed64)60);
        var platform = MockMotorAgentTestFactory.CreatePlatformTransform(
            platformRotation: FixedQuaternion.FromEulerAngles(
                slopeAngle,
                Fixed64.Zero,
                Fixed64.Zero)
        );

        var scout = MockMotorAgentTestFactory.CreateFallingAgent(
            startPosition: new Vector3d(0, 2, 0),
            surfaceLevel: Fixed64.Zero,
            platformMatrix: platform,
            surfaceNormal: platform.Up);
        var slide = TestRequire.NotNull(TestRequire.NotNull(scout.Motor).Handler.Slide);

        for (int i = 0; i < 32; i++)
        {
            TestWorld.Context.Simulate();
            scout.Simulate();
            if (scout.Motor.IsOnSolid)
                break;
        }

        // simulate 1 more frame to capture grounded slope
        TestWorld.Context.Simulate();
        scout.Simulate();

        scout.Motor.IsOnSolid.Should().BeTrue();
        slide.IsSliding.Should().BeTrue();
    }

    [Fact]
    public void Given_SlideLocomotionDisabled_When_OnSteepSlope_Then_ShouldNotSlide()
    {
        var slopeAngle = FixedMath.DegToRad((Fixed64)60);
        var platform = MockMotorAgentTestFactory.CreatePlatformTransform(
            platformRotation: FixedQuaternion.FromEulerAngles(slopeAngle, Fixed64.Zero, Fixed64.Zero)
        );

        var scout = MockMotorAgentTestFactory.CreatePlatformAgent(
            platformMatrix: platform,
            surfaceNormal: platform.Up);
        var slide = TestRequire.NotNull(TestRequire.NotNull(scout.Motor).Handler.Slide);
        slide.IsEnabled = false;

        for (int i = 0; i < 3; i++)
        {
            TestWorld.Context.Simulate();
            scout.Simulate();
        }

        slide.IsSliding.Should().BeFalse();
    }
}
