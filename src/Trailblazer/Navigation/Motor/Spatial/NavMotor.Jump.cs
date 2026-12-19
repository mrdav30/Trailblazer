//=======================================================================
// NavMotor.Jump.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <content>Proposes spatial launches and spends them only on accepted motor travel.</content>
public partial class NavMotor
{
    private enum Launch { None, Jump, Breach, Detach, HorizontalDetach }

    private Launch _launch;
    private Vector3d _launchDirection;
    private Vector3d _baseTravel;
    private Fixed64 _unassistedVertical;
    private Fixed64? _nextCooldown;
    private bool _releaseHold;
    private Fixed64 _launchHold;

    /// <summary>Gets whether the open traversal proposes a jump, climb detach or breach.</summary>
    /// <remarks>Use this to check for separation from support during host resolution.
    /// Wait for finalization before treating the proposal as an accepted launch.</remarks>
    public bool HasPendingLaunch => _launch != Launch.None;

    /// <summary>
    /// Computes the vertical jump speed required to reach the desired jump height (apex).
    /// </summary>
    /// <returns>The initial vertical velocity needed for the jump.</returns>
    public Fixed64 GetVerticalJumpSpeed() => JumpModule == null
        ? Fixed64.Zero
        : JumpModule.LaunchSpeed(Handler.Forces.GravityForce);

    private void PrepareLaunch(Vector3d correction)
    {
        JumpLocomotion jump = JumpModule!;
        Fixed64 speed = GetVerticalJumpSpeed();
        _launchHold = jump.GetHoldDuration(speed);
        if (IsInLiquid)
        {
            _launchDirection = Vector3d.Up;
            speed *= WaterModule!.BreachJumpMultiplier;
        }
        else if (HasPendingClimb)
        {
            _launchDirection = ClimbControl.DetachDirection(_grip.UpDirection,
                _grip.SurfaceNormal, jump.PerpendicularJumpAmount);
        }
        else
        {
            _launchDirection = jump.IsJumping ? jump.FrameJumpDirection
                : Vector3d.Slerp(Vector3d.Up, CurrentState.SurfaceNormal, jump.PerpendicularJumpAmount);
        }

        // Apply the impulse after gravity, cancelling downward speed only for a representable launch.
        _unassistedVertical = _forceOutput.Y;
        Vector3d proposed = _forceOutput;
        proposed.Y = FixedMath.Max(Fixed64.Zero, proposed.Y);
        // The approach correction can lift a downhill step even without any jump impulse.
        _baseTravel = proposed * DeltaTime + correction;
        var impulse = _launchDirection * speed;
        proposed += impulse;
        Vector3d travel = proposed * DeltaTime + correction;
        if (JumpAllowance.AcceptsAscent(travel.Y, _baseTravel.Y))
            _launch = HasPendingClimb ? Launch.Detach : IsInLiquid ? Launch.Breach : Launch.Jump;
        else if (HasPendingClimb && impulse.Y * DeltaTime == Fixed64.Zero && TravelsOutward(travel))
            _launch = Launch.HorizontalDetach;
        else
            return;

        _forceOutput = proposed;
    }

    private bool TravelsOutward(Vector3d travel)
    {
        // A vertical correction alone cannot prove a horizontal detach, even on a tilted wall.
        Vector3d outward = new(_launchDirection.X, Fixed64.Zero, _launchDirection.Z);
        return Vector3d.CompareProjection(travel, Vector3d.Zero, outward) > 0
            && Vector3d.CompareProjection(travel, _baseTravel, outward) > 0;
    }

    private Launch CommitJump(ref Vector3d displacement, Vector3d external, TraversalMedium medium)
    {
        JumpLocomotion? jump = JumpModule;
        if (jump == null)
            return Launch.None;

        if (jump.IsCoolingDown)
            jump.SetCooldown(_nextCooldown);
        if (_releaseHold)
            jump.IsHoldingJump = false;
        if (_launch == Launch.None)
            return Launch.None;

        Launch launch = _launch;
        _launch = Launch.None;
        Vector3d accepted = displacement - external;
        bool advanced = launch == Launch.HorizontalDetach
            ? TravelsOutward(accepted)
            : JumpAllowance.AcceptsAscent(accepted.Y, _baseTravel.Y);
        if (!advanced || medium != TraversalMedium.Gas)
        {
            // The host keeps the accepted pose. Only unassisted ascent can seed the next stroke.
            if (launch == Launch.Breach)
                displacement.Y = external.Y + WaterControl.RejectedBreach(accepted.Y, _baseTravel.Y);
            _forceOutput.Y = _unassistedVertical;
            return Launch.None;
        }

        jump.FrameJumpDirection = _launchDirection;
        jump.RegisterJump(_launchHold);
        if (launch == Launch.HorizontalDetach)
            jump.IsHoldingJump = false;
        return launch;
    }

    private void CommitAirborneJump(Fixed64 vertical)
    {
        if (JumpModule is not { IsEnabled: true } jump)
            return;
        // Blocked ascent can stop below a reported ceiling, or with no ceiling sample.
        if (vertical <= Fixed64.Zero)
            jump.IsHoldingJump = false;
        if (!jump.IsCoolingDown && Handler.Jumps.StartsFall(Handler.Move.FrameVelocity.Y, vertical))
            jump.StartCooldown();
    }

    private void TrackLaunch(Launch launch, ref MotorNotifications notifications)
    {
        if (launch == Launch.Breach)
            notifications.Signals |= MotorSignal.StartWaterBreach;
        else
        {
            notifications.Signals |= MotorSignal.StartJump;
            notifications.JumpDuration = JumpModule!.AvoidGroundingTimer;
        }
    }
}
