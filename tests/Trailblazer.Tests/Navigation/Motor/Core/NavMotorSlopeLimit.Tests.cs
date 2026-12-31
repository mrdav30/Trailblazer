using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class NavMotorSlopeLimitTests
{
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
        Assert.True(motor.IsTooSteep(angle + Fixed64.MinIncrement));
        Assert.True(motor.IsTooSteep(angle));
        Assert.True(motor.IsTooSteep(angle - Fixed64.MinIncrement));

        // Walkability includes the cutoff one epsilon below the authored limit.
        motor.SetLocomotionProfile(Profile(angle + Fixed64.Epsilon - Fixed64.MinIncrement));
        Assert.False(motor.IsGrounded);
        motor.SetLocomotionProfile(Profile(angle + Fixed64.Epsilon));
        Assert.True(motor.IsGrounded);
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
