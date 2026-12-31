using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class NavMotorSlopeLimitTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void SlopeBandExcludesOneDegreeAndEndsAtTheWalkableCutoff(int sign)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Ground(Vector3d.Up));
        var limit = (Fixed64)45;
        var cutoff = limit - Fixed64.Epsilon;
        var raw = Fixed64.MinIncrement;

        Check(Fixed64.Zero, false, false);
        Check(Fixed64.One, false, false);
        Check(Fixed64.One + raw, true, false);
        Check(cutoff - raw, true, false);
        Check(cutoff, true, false);
        Check(cutoff + raw, false, true);
        Check(limit, false, true);
        Check(limit + Fixed64.Epsilon, false, true);

        motor.Handler.Move.SlopeLimit = Fixed64.MinValue;
        Check(Fixed64.Zero, false, false);
        Check(raw, false, true);
        motor.Handler.Move.SlopeLimit = Fixed64.MaxValue;
        Check(Fixed64.OneEighty, true, false);
        Check(Fixed64.OneEighty + raw, false, true);

        motor.SyncTraversalState(new TrekCondition { Medium = TraversalMedium.Gas });
        Check(limit, false, false);
        Check(Fixed64.OneEighty + raw, false, false);

        void Check(Fixed64 magnitude, bool onSlope, bool tooSteep)
        {
            var angle = sign > 0 ? magnitude : -magnitude;
            Assert.Equal(onSlope, motor.IsOnSlope(angle));
            Assert.Equal(tooSteep, motor.IsTooSteep(angle));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SignedCurveStillAppliesAtTheLastWalkableAngle(bool uphill)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var support = Ground(new Vector3d(1, 1, 0).Normalized);
        var direction = uphill ? Vector3d.Left : Vector3d.Right;
        var limit = (Fixed64)45 + Fixed64.Epsilon;
        var tuned = new NavMotor(world, support, Profile(limit));
        var control = new NavMotor(world, support, Profile(limit));
        control.Handler.Move.ModifySpeedOnSlope = false;

        // Keep both control requests below Fast so the speed cap cannot mask the curve.
        world.Simulate();
        var step = Advance(tuned, Fixed64.Quarter);
        var expected = Advance(control, Fixed64.FromFraction(uphill ? 2 : 3, 10));
        world.LateSimulate();
        Assert.NotEqual(Fixed64.Zero, step.X);
        Assert.Equal(expected, step);

        Vector3d Advance(NavMotor motor, Fixed64 speed)
        {
            motor.Handler.Move.MaxSidewaysSpeed = Fixed64.One;
            var request = new TrekRequest { Direction = direction, Speed = TrekSpeed.FromUnitsPerSecond(speed) };
            Assert.True(motor.Simulate(request, out var travel, out _, out _));
            Assert.Equal((Fixed64)(uphill ? 45 : -45), motor.FrameSlopeAngle);
            motor.LateSimulate(travel, Vector3d.Zero, FixedQuaternion.Identity, support);
            return travel;
        }
    }

    [Fact]
    public void ProbeCutoffAlwaysFitsTheAngleDomain()
    {
        Assert.Equal(Fixed64.Zero, MoveLocomotion.GetMaximumWalkableAngle(Fixed64.MinValue));
        Assert.Equal(Fixed64.Zero, MoveLocomotion.GetMaximumWalkableAngle(Fixed64.Epsilon));
        Assert.Equal(Fixed64.OneEighty - Fixed64.Epsilon, MoveLocomotion.GetMaximumWalkableAngle(Fixed64.OneEighty));
        Assert.Equal(Fixed64.OneEighty, MoveLocomotion.GetMaximumWalkableAngle(Fixed64.MaxValue));
    }

    [Fact]
    public void ReplacingMoveReclassifiesTheSameInclineAtTheEffectiveLimit()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Ground(new Vector3d(1, 1, 0).Normalized));
        var angle = (Fixed64)45;
        Assert.Equal(angle, motor.CurrentState.SlopeAngle);
        Assert.False(motor.IsGrounded);
        Assert.False(motor.IsOnSlope(angle));
        Assert.True(motor.IsTooSteep(angle + Fixed64.MinIncrement));
        Assert.True(motor.IsTooSteep(angle));
        Assert.True(motor.IsTooSteep(angle - Fixed64.MinIncrement));

        // Walkability includes the cutoff one epsilon below the authored limit.
        motor.SetLocomotionProfile(Profile(angle + Fixed64.Epsilon - Fixed64.MinIncrement));
        Assert.False(motor.IsGrounded);
        Assert.False(motor.IsOnSlope(-angle));
        motor.SetLocomotionProfile(Profile(angle + Fixed64.Epsilon));
        Assert.True(motor.IsGrounded);
        Assert.True(motor.IsOnSlope(-angle));
        Assert.False(motor.IsTooSteep(-angle));

        motor.SetLocomotionProfile(Profile(Fixed64.Zero));
        Assert.False(motor.IsGrounded);
        motor.SyncTraversalState(Ground(Vector3d.Up));
        Assert.True(motor.IsGrounded);
    }

    [Fact]
    public void EqualUpDotsCanStraddleTheSpatialWalkabilityBoundary()
    {
        // Changing Y by one raw unit leaves the normalized Y unchanged.
        // Vector3d.Angle also accounts for the rounded vector's length.
        var x = Fixed64.FromRaw(3037000300);
        var y = Fixed64.FromRaw(3037000308);
        var walkable = new Vector3d(x, y, default).Normalized;
        var steep = new Vector3d(x, y - Fixed64.MinIncrement, default).Normalized;
        Assert.Equal(Vector3d.Dot(walkable, Vector3d.Up), Vector3d.Dot(steep, Vector3d.Up));

        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Ground(walkable), Profile((Fixed64)45));
        Assert.True(motor.IsGrounded);
        motor.SyncTraversalState(Ground(steep));
        Assert.False(motor.IsGrounded);
    }

    private static LocomotionProfile Profile(Fixed64 limit)
    {
        var profile = LocomotionProfile.CreateCoreOnly();
        profile.Move.SlopeLimit = limit;
        return profile;
    }

    private static TrekCondition Ground(Vector3d normal) => new()
    {
        Medium = TraversalMedium.Solid,
        GroundState = new GroundCondition { SurfaceNormal = normal }
    };
}
