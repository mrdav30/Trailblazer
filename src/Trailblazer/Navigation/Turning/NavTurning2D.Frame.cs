//=======================================================================
// NavTurning2D.Frame.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System.Runtime.CompilerServices;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Turning;

/// <content>Stages one goal against the accepted orientation. The frame owner validates its clock.</content>
public sealed partial class NavTurning2D
{
    private TurnStep _step;
    private Fixed64 _nextTarget;
    private Fixed64 _proposal;

    internal Fixed64? PreparedGoal => _step > TurnStep.Idle ? _nextTarget : null;

    // An explicit aim already inside the alignment threshold proposes a
    // hold. Accepting that exact encoding also completes the request.
    internal bool ProposedGoal => _step == TurnStep.Aligned || PreparedGoal == _proposal;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private TurnStep SelectRequest()
    {
        if (!TargetReached)
        {
            _nextTarget = _requests.Target;
            return TurnStep.Active;
        }
        if (_requests.PendingTarget is Fixed64 waiting)
        {
            _nextTarget = waiting;
            return TurnStep.Start;
        }
        return TurnStep.Idle;
    }

    internal Fixed64 PrepareMotion(Fixed64 current, Vector2d? facing, Vector2d travel, Fixed64 delta)
    {
        _step = CanTurn ? ChooseStep(current, facing, travel) : TurnStep.Idle;
        if (Mode == NavigationMode2D.TopDown)
        {
            _proposal = Propose(current, delta);
            return _proposal;
        }
        return _step <= TurnStep.Idle ? current : _nextTarget;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private TurnStep ChooseStep(Fixed64 current, Vector2d? facing, Vector2d travel)
    {
        // A frame heading can interrupt an existing request only when explicit.
        // A zero-rate profile must not start a stale goal from today's input.
        if (!facing.HasValue)
        {
            var request = SelectRequest();
            if (request != TurnStep.Idle)
                return request;
        }
        if (!_settings.AcceptsFrameAim)
            return TurnStep.Idle;

        var direction = facing ?? travel;
        var step = Mode == NavigationMode2D.SideView
            ? AimHorizontal(current, direction.X, facing.HasValue) : AimAngle(current, direction, facing.HasValue);
        if (facing.HasValue)
            return step;
        // Travel can start a turn, but only an explicit aim supersedes a collision.
        if (step == TurnStep.Retarget)
            return TurnStep.Start;
        return _collision.Armed ? ConsiderCollision(current) : TurnStep.Idle;
    }

    private TurnStep ConsiderCollision(Fixed64 current)
    {
        var minimum = _collision.MinimumTravel(_context.FrameRate);
        if (Vector2d.CompareMagnitudeSquared(_collision.Travel, new Vector2d(minimum, default)) < 0)
            return TurnStep.Idle;

        // Retarget and cancel both disarm the report. A buffered request takes priority.
        if (!_collision.Allows(_context, NavigatorOwned, _frame) || !_collision.Armed || !CanTurn || HasPendingTurn)
            return TurnStep.Idle;

        var aim = Mode == NavigationMode2D.SideView
            ? AimHorizontal(current, _collision.Travel.X)
            : AimAngle(current, _collision.Travel, explicitFacing: false);
        return aim == TurnStep.Idle ? TurnStep.ConsumeCollision : TurnStep.BufferCollision;
    }

    private TurnStep AimHorizontal(Fixed64 current, Fixed64 horizontal, bool explicitFacing = false)
    {
        if (horizontal == Fixed64.Zero)
            return TurnStep.Idle;
        _nextTarget = horizontal < Fixed64.Zero ? -Fixed64.One : Fixed64.One;
        return current == _nextTarget && !explicitFacing ? TurnStep.Idle : TurnStep.Retarget;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private TurnStep AimAngle(Fixed64 current, Vector2d direction, bool explicitFacing)
    {
        if (direction == Vector2d.Zero)
            return TurnStep.Idle;
        _nextTarget = Angle(direction);
        if (FixedMath.Abs(NavigationPose2D.WrapDelta(_nextTarget - current)) > MinimumTurnRadians)
            return TurnStep.Retarget;
        // Hold a nearly aligned pose, but retain the requested angle in case
        // the host deflects an explicit lock-on during resolution.
        return explicitFacing ? TurnStep.Aligned : TurnStep.Idle;
    }

    internal void HoldStep() => _step = TurnStep.Idle;

    internal void DiscardStep() => _step = TurnStep.None;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool CommitStep(Fixed64 accepted)
    {
        var step = _step;
        DiscardStep();
        if (step == TurnStep.Idle)
            return false;
        if (step != TurnStep.Active)
        {
            _requests.Commit(step, _nextTarget, ref _collision);
            if (step < TurnStep.Idle)
                return false;
        }
        if (Reached(accepted, step))
            _requests.Stop();
        return true;
    }

    private bool Reached(Fixed64 accepted, TurnStep step) =>
        accepted == _requests.Target || (step == TurnStep.Aligned && accepted == _proposal);
}
