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
    private enum Step : byte
    {
        None, Idle, Active, Start, Aim, Aligned
    }

    private Step _step;
    private Fixed64 _nextTarget;
    private Fixed64 _alignedRotation;

    internal Fixed64? PreparedGoal => _step > Step.Idle ? _nextTarget : null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Step SelectRequest()
    {
        if (!TargetReached)
        {
            _nextTarget = _requests.Target;
            return Step.Active;
        }
        if (_requests.PendingTarget is Fixed64 waiting)
        {
            _nextTarget = waiting;
            return Step.Start;
        }
        return Step.Idle;
    }

    internal Fixed64 PrepareMotion(Fixed64 current, Vector2d? facing, Vector2d travel)
    {
        _step = CanTurn ? ChooseStep(current, facing, travel) : Step.Idle;
        if (Mode == NavigationMode2D.TopDown)
            return Propose(current, _context.DeltaTime);
        return _step == Step.Idle ? current : _nextTarget;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Step ChooseStep(Fixed64 current, Vector2d? facing, Vector2d travel)
    {
        // A frame heading can interrupt an existing request only when explicit.
        // A zero-rate profile must not start a stale goal from today's input.
        if (!facing.HasValue)
        {
            var request = SelectRequest();
            if (request != Step.Idle)
                return request;
        }
        if (_settings.Rate == Fixed64.Zero && _settings.Mode != TurnMode.Immediate)
            return Step.Idle;

        var direction = facing ?? travel;
        return Mode == NavigationMode2D.SideView
            ? AimHorizontal(current, direction.X) : AimAngle(current, direction, facing.HasValue);
    }

    private Step AimHorizontal(Fixed64 current, Fixed64 horizontal)
    {
        if (horizontal == Fixed64.Zero)
            return Step.Idle;
        _nextTarget = horizontal < Fixed64.Zero ? -Fixed64.One : Fixed64.One;
        return current == _nextTarget && TargetReached && !HasPendingTurn ? Step.Idle : Step.Aim;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Step AimAngle(Fixed64 current, Vector2d direction, bool explicitFacing)
    {
        if (direction == Vector2d.Zero)
            return Step.Idle;
        _nextTarget = Angle(direction);
        if (FixedMath.Abs(NavigationPose2D.WrapDelta(_nextTarget - current)) > MinimumTurnRadians)
            return Step.Aim;
        // Hold a nearly aligned pose, but retain the requested angle in case
        // the host deflects an explicit lock-on during resolution.
        _alignedRotation = current;
        return explicitFacing ? Step.Aligned : Step.Idle;
    }

    internal void HoldStep() => _step = Step.Idle;

    internal void DiscardStep() => _step = Step.None;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool CommitStep(Fixed64 accepted)
    {
        var step = _step;
        DiscardStep();
        if (step == Step.Idle)
            return false;

        // A rejected final step keeps its active target. A queued successor
        // retains its own rate until the next frame promotes it.
        if (step != Step.Active)
            _requests.Start(_nextTarget, step == Step.Start ? _requests.PendingRate : default);
        if (Reached(accepted, step))
            _requests.Stop();
        return true;
    }

    private bool Reached(Fixed64 accepted, Step step) =>
        accepted == _requests.Target || (step == Step.Aligned && accepted == _alignedRotation);
}
