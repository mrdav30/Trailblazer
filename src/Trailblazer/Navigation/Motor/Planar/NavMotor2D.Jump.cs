//=======================================================================
// NavMotor2D.Jump.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <content>Stages side-view speed resets and tuned impulses until the host accepts a launch.</content>
public sealed partial class NavMotor2D
{
    private JumpState2D _jump;
    private (Vector2d Direction, Fixed64 Horizontal, Fixed64 BaseTravel) _launch;

    internal bool CanStartJump(in TrekRequest2D input) =>
        Handler.HasJumpSupport && AllowsLaunch(input);

    private bool AllowsLaunch(in TrekRequest2D input) =>
        input.JumpRequested && !input.BlockJump && !_jump.Cooldown.HasValue && Handler.Profile.JumpEnabled
        && (_capabilities & TraversalCapability.Jump) != 0;

    private bool TryStageLaunch(Fixed64 deltaTime)
    {
        // Tuned jumps add their impulse after gravity and any held extension.
        if (Handler.Jump!.UsesImpulse)
            return true;

        // A settings-only jump replaces speed before gravity. After a profile swap it can
        // request less travel than the actor already has. Keep ordinary motion in that case.
        var settings = Handler.Profile.Settings;
        var gravity = Handler.Forces.Gravity;
        Fixed64 speed = Fixed64.MultiplyAdd(-gravity, deltaTime, settings.JumpSpeed);
        _launch.BaseTravel = _preparedVertical == Fixed64.Zero
            ? Fixed64.Zero
            : Multiply(StepVertical(false, gravity, deltaTime, Handler.Forces.Limit), deltaTime);
        if (!JumpAllowance.AcceptsAscent(Multiply(speed, deltaTime), _launch.BaseTravel))
            return false;
        _preparedVertical = speed;
        return true;
    }

    private Vector2d PrepareImpulse(Vector2d center, in TrekRequest2D input, JumpLocomotion2D tuning,
        bool controlled, Fixed64 deltaTime)
    {
        var settings = Handler.Profile.Settings;
        var gravity = Handler.Forces.Gravity;
        var limit = Handler.Forces.Limit;
        var prior = tuning.State;
        _jump.Direction = prior.Direction;
        var velocity = new Vector2d(prior.Horizontal,
            IsGrounded ? Fixed64.Zero : StepVertical(controlled, gravity, deltaTime, limit));
        if (input.JumpHeld && Handler.IsHoldingJump
            && JumpTiming.CanExtend(_context.ElapsedTime, prior.Start, prior.HoldDuration))
        {
            _jump.HoldDuration = prior.HoldDuration;
            _jump.Start = prior.Start;
            velocity = Add(velocity, prior.Direction * Multiply(gravity, deltaTime));
        }

        // Clamp after hold compensation so a large gravity step cannot turn a hold into a boost.
        if (!controlled)
            velocity.Y = FallSpeed.Clamp(velocity.Y, limit);
        _jump.Horizontal = velocity.X;
        if (_preparedJump)
            velocity = PrepareLaunch(velocity, tuning.PerpendicularJumpAmount, settings.JumpSpeed, deltaTime);

        _preparedVertical = velocity.Y;
        // A vertical impulse contributes no X travel even when Move or a carrier does.
        Fixed64 travelX = velocity.X == Fixed64.Zero ? Fixed64.Zero : Multiply(velocity.X, deltaTime);
        return Add(center, new Vector2d(travelX, Multiply(velocity.Y, deltaTime)));
    }

    private Vector2d PrepareLaunch(Vector2d velocity, Fixed64 amount, Fixed64 speed, Fixed64 deltaTime)
    {
        // As in the spatial motor, add the impulse after gravity, retaining any remaining ascent.
        var direction = LaunchDirection(amount);
        var baseline = new Vector2d(velocity.X, FixedMath.Max(Fixed64.Zero, velocity.Y));
        var launched = Add(baseline, direction * speed);
        Fixed64 baseTravel = Multiply(baseline.Y, deltaTime);
        _preparedJump = JumpAllowance.AcceptsAscent(Multiply(launched.Y, deltaTime), baseTravel);
        _launch = (direction, launched.X, baseTravel);
        return _preparedJump ? launched : velocity;
    }

    private Vector2d LaunchDirection(Fixed64 amount)
    {
        // An extra launch keeps the first launch axis even if support has since disappeared.
        if (!IsGrounded)
            return _jump.Direction == default ? Vector2d.Forward : _jump.Direction;
        var normal = CurrentState.Support!.Value.Normal;
        if (amount == Fixed64.One)
            return normal;
        // Embed the side-view plane in spatial XY for the same angular interpolation about Up.
        var direction = Vector3d.Slerp(Vector3d.Up, new Vector3d(normal.X, normal.Y, Fixed64.Zero), amount);
        return new Vector2d(direction.X, direction.Y);
    }

    private void CommitImpulse(Vector2d target, Vector2d accepted, Fixed64 vertical)
    {
        if (_preparedJump)
        {
            var profile = Handler.Profile;
            _jump.Direction = _launch.Direction;
            _jump.Horizontal = _launch.Horizontal;
            _jump.HoldDuration = profile.Jump!.ExtraJumpHeight / profile.Settings.JumpSpeed;
            _jump.Start = _context.ElapsedTime;
        }
        if (_jump.Horizontal != Fixed64.Zero)
            _jump.Horizontal = MotionAcceptance.Component(_jump.Horizontal, target.X - PreparedCarry.X - Pose.Center.X,
                accepted.X - Pose.Center.X - PreparedCarry.X);
        if (vertical <= Fixed64.Zero)
            _jump.HoldDuration = default;
        if (_jump.HoldDuration == Fixed64.Zero)
            _jump.Start = default;
        Handler.Jump!.State = _jump;
    }
}
