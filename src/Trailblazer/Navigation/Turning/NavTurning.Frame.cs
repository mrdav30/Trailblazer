//=======================================================================
// NavTurning.Frame.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;

namespace Trailblazer.Navigation.Turning;

/// <content>Stages one voluntary turn and reconciles it with the host's accepted pose.</content>
public partial class NavTurning
{
    // Keep the committed request slots intact until acceptance. Only a new goal
    // needs staged data. An active turn already owns its target and fraction.
    private enum Step : byte
    {
        None, Idle, Active, Start, Retarget, Aligned, ConsumeCollision, BufferCollision
    }

    private Step _step;
    private FixedQuaternion _nextTarget;
    private FixedQuaternion _proposal;
    private bool _preparing;
    private long _frame;
    private object? _lifetime;

    internal bool NavigatorOwned { get; set; }

    /// <summary>Whether a proposal, including an idle step, awaits acceptance or abort.</summary>
    public bool IsTurnPrepared => _step != Step.None;

    /// <summary>
    /// Proposes a voluntary rotation from committed snapshots. Returns the input rotation when idle.
    /// Finish every standalone step with <see cref="CommitTurn"/> or <see cref="AbortTurn"/>.
    /// </summary>
    public FixedQuaternion PrepareTurn(
        Vector3d position, Vector3d lastPosition, Vector3d forward, FixedQuaternion rotation)
    {
        RequireStandalone();
        RequireNoProposal();
        ChronicleGuard.ThrowIfArgument(rotation == FixedQuaternion.Zero, nameof(rotation),
            "Supply a nonzero rotation for the committed pose.");
        var context = RequireContext();
        TrailblazerWorldContext.ThrowIfUnusable(context);
        _frame = context.FrameCount;
        _lifetime = context.ClockLifetime;
        Prepare(position, lastPosition, forward, rotation, default, false);
        return _proposal;
    }

    /// <summary>
    /// Commits the actual nonzero orientation for this fixed step. The caller owns the pose.
    /// A blocked turn remains active and its successor waits.
    /// </summary>
    public void CommitTurn(FixedQuaternion acceptedRotation)
    {
        RequireStandalone();
        ChronicleGuard.ThrowIfTrue(!IsTurnPrepared, message: "Prepare a turn before committing it.");
        ValidateFrame();
        ChronicleGuard.ThrowIfArgument(acceptedRotation == FixedQuaternion.Zero, nameof(acceptedRotation),
            "The accepted rotation must be nonzero.");
        Accept(acceptedRotation);
    }

    /// <summary>Discards an outstanding standalone proposal, even after the clock advances.</summary>
    public void AbortTurn()
    {
        RequireStandalone();
        Discard();
    }

    private void RequireStandalone() =>
        ChronicleGuard.ThrowIfTrue(NavigatorOwned || _preparing,
            message: "Step standalone turns outside callbacks. Step Navigator-owned turns through the Navigator.");

    private void RequireNoProposal() =>
        ChronicleGuard.ThrowIfTrue(IsTurnPrepared,
            message: "Commit or abort the prepared turn before changing turn intent or recording state.");

    internal void Discard()
    {
        _step = Step.None;
        _lifetime = null;
    }

    private void ValidateFrame()
    {
        var context = RequireContext();
        TrailblazerWorldContext.ThrowIfUnusable(context);
        ChronicleGuard.ThrowIfTrue(_frame != context.FrameCount || !ReferenceEquals(_lifetime, context.ClockLifetime),
            message: "The prepared turn belongs to a different fixed frame or clock lifetime.");
    }

    internal FixedQuaternion Proposal => _proposal;

    internal bool HasCollision => _isColliding;

    internal bool IsIdle => TargetReached && !HasPendingTurn && !_isColliding;

    internal void PrepareIdle(in FixedQuaternion rotation)
    {
        _proposal = rotation;
        _step = Step.Idle;
    }

    // Integrated frames use the motor's existing frame and clock lifetime checks.
    internal void Prepare(in Vector3d position, in Vector3d lastPosition,
        Vector3d forward, in FixedQuaternion rotation, Vector3d direction, bool explicitFacing)
    {
        _proposal = rotation;
        _step = CanTurn
            ? ChooseStep(position, lastPosition, forward, direction, explicitFacing)
            : Step.Idle;
    }

    private Step ChooseStep(in Vector3d position, in Vector3d lastPosition, Vector3d forward,
        Vector3d direction, bool explicitFacing)
    {
        if (TryCheckAlignment(forward, direction, _minTurnRequiredAngle, out bool aligned)
            && (explicitFacing || !aligned))
            return Aim(direction, explicitFacing, aligned);

        if (!TargetReached)
        {
            Interpolate(TargetRotation, _activeInterpolation);
            return Step.Active;
        }

        if (_pendingTarget is FixedQuaternion waiting)
        {
            _nextTarget = waiting;
            Interpolate(waiting, _pendingInterpolation);
            return Step.Start;
        }

        return _isColliding ? ConsiderCollision(position - lastPosition, forward) : Step.Idle;
    }

    private Step Aim(Vector3d direction, bool explicitFacing, bool aligned)
    {
        _nextTarget = FixedQuaternion.FromDirection(direction);
        if (aligned)
            return Step.Aligned;
        Interpolate(_nextTarget, default);
        return explicitFacing ? Step.Retarget : Step.Start;
    }

    private void Interpolate(FixedQuaternion target, Fixed64 fraction)
    {
        var t = fraction > Fixed64.Zero
            ? fraction
            : FixedMath.Clamp(TurnRate * DeltaTime, Fixed64.Zero, Fixed64.One);
        // A full step lands exactly on the authored quaternion. Avoid a
        // trigonometric round trip and a second physical-angle measurement.
        if (t == Fixed64.One)
        {
            _proposal = target;
            return;
        }

        var next = FixedQuaternion.Slerp(_proposal, target, t);
        _proposal = FixedQuaternion.Angle(next, target) <= _arriveThresholdAngle ? target : next;
    }

    private Step ConsiderCollision(Vector3d delta, Vector3d forward)
    {
        if (delta.MagnitudeSquared < GetCollisionTurnThreshold())
            return Step.Idle;

        _preparing = true;
        try
        {
            bool allowed = AllowCollisionTurn();
            if (!NavigatorOwned)
                ValidateFrame();
            if (!allowed)
                return Step.Idle;
            if (!NeedsTurn(forward, delta))
                return Step.ConsumeCollision;

            _nextTarget = FixedQuaternion.FromDirection(delta);
            return Step.BufferCollision;
        }
        finally
        {
            _preparing = false;
        }
    }

    internal void Accept(in FixedQuaternion accepted)
    {
        var step = _step;
        Discard();
        if (step == Step.Idle)
            return;

        if (step is Step.BufferCollision or Step.ConsumeCollision)
        {
            CommitCollision(step);
            return;
        }

        if (step != Step.Active)
            ActivateTarget(step);

        // Full acceptance already ran the snap test. Only a different pose
        // (including carrier rotation) needs another physical angle check.
        if (Reached(accepted, step))
            StopTurn();
    }

    private void CommitCollision(Step step)
    {
        _isColliding = false;
        if (step == Step.BufferCollision)
            _pendingTarget = _nextTarget;
    }

    private void ActivateTarget(Step step)
    {
        if (step == Step.Start)
            StartTurn(_nextTarget, _pendingInterpolation);
        else
        {
            StartTurn(_nextTarget, default);
            _isColliding = false;
        }
    }

    private bool Reached(FixedQuaternion accepted, Step step) =>
        accepted == _proposal
            ? step == Step.Aligned || accepted == TargetRotation
            : FixedQuaternion.Angle(accepted, TargetRotation) <= _arriveThresholdAngle;
}
