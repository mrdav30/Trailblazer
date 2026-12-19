//=======================================================================
// NavMotor2D.Events.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <content>Compares accepted movement with the controls held before this planar step.</content>
public sealed partial class NavMotor2D
{
    private void CollectNotifications(MotorSignal active, bool wasMantling, bool hadJump,
        Fixed64? fallStart, bool launched, ref MotorNotifications notifications)
    {
        notifications.TrackControl((active & MotorSignal.StopFlight) != 0, Handler.Fly?.IsFlying == true,
            (active & MotorSignal.StopSwim) != 0, Handler.Water?.IsSwimming == true);
        if (Handler.Water is { IsDrowning: true } water)
        {
            notifications.Signals |= MotorSignal.Drowning;
            notifications.UnderwaterTimer = water.UnderwaterTimer;
        }

        if (Mode == NavigationMode2D.SideView)
        {
            if (Handler.Climb is { } climb)
                notifications.TrackClimb((active & MotorSignal.StopClimb) != 0, climb.IsClimbing,
                    _pendingMantle && !wasMantling, _lostGrip);
            TrackAirtime(hadJump, launched, ref notifications);
            TrackDescent(fallStart, ref notifications);
        }
    }

    private void TrackAirtime(bool hadJump, bool launched, ref MotorNotifications notifications)
    {
        if (launched && Handler.JumpCount > 0)
        {
            notifications.Signals |= _preparedWater ? MotorSignal.StartWaterBreach : MotorSignal.StartJump;
            notifications.JumpDuration = JumpLocomotion.DefaultAvoidGroundingTimer;
        }
        else if (hadJump)
        {
            if (Handler.JumpCount == 0 && Handler.Climb?.IsClimbing != true)
                notifications.Signals |= IsInLiquid ? MotorSignal.StopWaterBreach : MotorSignal.StopJump;
        }
        else if (WasInGas && IsOnSolid && !_pendingMantle && Handler.ActiveControl == MotorSignal.None)
            notifications.Signals |= MotorSignal.LandedFall;
    }

    private void TrackDescent(Fixed64? start, ref MotorNotifications notifications)
    {
        var fall = Handler.Fall!;
        var height = Pose.Center.Y;
        if (start.HasValue)
        {
            if (IsGrounded || fall.Start.HasValue)
                notifications.TrackFall(start.Value, height, fall.MaxFallHeight, IsGrounded);
        }
        else if (fall.Start.HasValue)
            notifications.Signals |= MotorSignal.StartFall;
    }
}
