using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Turning;

public sealed class TurnHostWorkflowTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(-1, false)]
    [InlineData(-1, true)]
    public void ScoutsTurnBeforeMovingThenBrakeAndRecoverAfterDeflection(int travelSign, bool releaseStick)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var settings = TurnSettings.AngularSpeed(Fixed64.HalfPi);
        var planar = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = settings };
        var spatial = new NavTurning(context, Fixed64.Half) { Settings = settings };

        // Give both scouts the same acceleration and top speed, including in reverse.
        var acceleration = (Fixed64)4;
        var tuning = new LocomotionProfile2D(NavigationMotorSettings2D.TopDown(Fixed64.Half))
            .WithMove(new MoveLocomotion2D(acceleration, acceleration));
        var motor2D = new NavMotor2D(context, planar.Mode, TopDown(default), tuning);
        var ground = new TrekCondition
        {
            Medium = TraversalMedium.Solid,
            GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
        };
        var motor = new NavMotor(context, ground);
        motor.Handler.Move.MaxGroundAcceleration = acceleration;
        motor.Handler.Move.MaxFastSpeed = motor.Handler.Move.MaxBackwardsSpeed = Fixed64.Half;
        var right = FixedQuaternion.FromDirection(Vector3d.Right);
        var rotation = right;
        var position = Vector3d.Zero;
        var previous = position;

        for (int frame = 1; frame <= 36; frame++)
        {
            context.Simulate();
            var angle = motor2D.Pose.RotationRadians;
            var forward = rotation.Rotate(Vector3d.Forward);
            bool aligned2D = NavTurning2D.IsAligned(angle, Vector2d.Forward, Fixed64.Deg2Rad * 5);
            bool aligned = NavTurning.IsAligned(forward, Vector3d.Forward, (Fixed64)5);
            Assert.Equal(frame is 18 or 19 or 36, aligned);
            Assert.Equal(aligned, aligned2D);

            // A direct host can either lower the rate to zero or release the stick at full rate.
            var input = new TrekRequest2D(releaseStick && !aligned2D ? null : Vector2d.Forward * (Fixed64)travelSign,
                false, Vector2d.Forward).WithRate(releaseStick || aligned2D ? TrekRate.Fast : TrekRate.Stationary);
            var target = motor2D.PrepareFrameMotion(input).Target;
            var nextAngle = planar.PrepareTurn(angle, input.Facing, motor2D.PreparedTravelHeading);

            var request = new TrekRequest
            {
                Origin = position,
                Rotation = rotation,
                Direction = releaseStick && !aligned ? Vector3d.Zero : Vector3d.Forward * (Fixed64)travelSign,
                FacingDirection = Vector3d.Forward,
                Rate = releaseStick || aligned ? TrekRate.Fast : TrekRate.Stationary
            };
            Assert.True(motor.TryTraversal(request, out var move, out var carry, out var delta));
            var next = spatial.PrepareTurn(position, previous, forward, rotation,
                request.FacingDirection, request.Direction) * delta;
            bool proposedAlignment = frame is >= 16 and <= 19 or >= 35;
            Assert.Equal(proposedAlignment, NavTurning2D.IsAligned(nextAngle, Vector2d.Forward, Fixed64.Deg2Rad * 5));
            Assert.Equal(proposedAlignment, NavTurning.IsAligned(next.Rotate(Vector3d.Forward), Vector3d.Forward, (Fixed64)5));

            // Refuse the last step of the turn, then knock both scouts back to Right while moving.
            var acceptedAngle = frame switch { 16 => angle, 19 => Fixed64.Zero, _ => nextAngle };
            rotation = frame switch { 16 => rotation, 19 => right, _ => next };
            previous = position;
            position += move + carry;
            position.Y = Fixed64.Zero; // Resolve gravity against the floor.
            planar.CommitTurn(acceptedAngle);
            motor2D.CommitFrameMotion(TopDown(new NavigationPose2D(target.Center, acceptedAngle)));
            spatial.CommitTurn(rotation);
            motor.FinalizeTraversal(position, previous, rotation, ground);
            context.LateSimulate();

            // ¼ and ½ unit/s take the scout 1/64 and 2/64. Both brake another 1/64
            // on release. Stationary caps planar speed at zero but lets the spatial scout brake.
            int distance = frame switch { < 18 => 0, 18 => 1, 19 => 3, < 36 => 4, _ => 5 };
            int planarDistance = !releaseStick && frame >= 20 ? distance - 1 : distance;
            Assert.Equal(Vector2d.Forward * Fixed64.FromFraction(travelSign * planarDistance, 64), motor2D.Pose.Center);
            Assert.Equal(Vector3d.Forward * Fixed64.FromFraction(travelSign * distance, 64), position);
        }
    }

    private static NavigationMotionResult2D TopDown(NavigationPose2D pose) =>
        new(pose, NavigationSupportStatus.NotApplicable);

    [Fact]
    public void StandaloneTurretsFollowTheLatestAimWithoutQueuingOldShots()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var planar = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = TurnSettings.Immediate };
        var spatial = new NavTurning(context, Fixed64.Half) { Settings = TurnSettings.Immediate };
        var angle = Fixed64.Zero;
        var rotation = FixedQuaternion.Identity;
        for (int step = 1; step <= 8; step++)
        {
            context.Simulate();
            var aim = new Vector2d(step, 4);
            var aim3D = new Vector3d(step, 0, 4);
            var forward = rotation.Rotate(Vector3d.Forward);
            planar.RetargetTurnDirection(angle, aim);
            spatial.RetargetTurnDirection(forward, aim3D);
            var nextAngle = planar.PrepareTurn(angle);
            var next = spatial.PrepareTurn(default, default, forward, rotation);
            if (step != 3)
            {
                angle = nextAngle;
                rotation = next;
            }
            planar.CommitTurn(angle);
            spatial.CommitTurn(rotation);
            context.LateSimulate();
            Assert.Equal(FixedMath.Atan2(aim.Y, aim.X), nextAngle);
            Assert.Equal(FixedQuaternion.FromDirection(aim3D), next);
            Assert.Equal(step != 3, planar.TargetReached);
            Assert.Equal(step != 3, spatial.TargetReached);
            Assert.False(planar.HasPendingTurn);
            Assert.False(spatial.HasPendingTurn);
        }
    }

    [Fact]
    public void UprightRiderRetriesAFlipWithoutFacingTheDecksTravel()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, OnDeck(default));
        var turn = new NavTurning2D(context, motor.Mode);
        var carry = Vector2d.Right * Fixed64.Quarter;
        turn.RequestTurnDirection(motor.Facing, -Vector2d.Right);
        for (int step = 1; step <= 3; step++)
        {
            context.Simulate();
            var target = motor.PrepareFrameMotion(default, carry).Target;
            var flip = turn.PrepareTurn(motor.Facing, null, motor.PreparedTravelHeading);
            Assert.Equal(-Vector2d.Right, flip);
            var accepted = step == 1 ? motor.Facing : flip;
            turn.CommitTurn(accepted);
            motor.CommitFrameMotion(OnDeck(target), accepted);
            context.LateSimulate();
            Assert.Equal(carry * (Fixed64)step, motor.Pose.Center);
            Assert.Equal(Fixed64.Zero, motor.Pose.RotationRadians);
            Assert.Equal(step == 1 ? Vector2d.Right : -Vector2d.Right, motor.Facing);
            Assert.Equal(step != 1, turn.TargetReached);
        }

        static NavigationMotionResult2D OnDeck(NavigationPose2D pose) =>
            new(pose, NavigationSupportStatus.Found, new NavigationSupport2D(pose.Center, Vector2d.Forward,
                default, new NavigationCarrier2D(7, 11, pose, default)));
    }
}
