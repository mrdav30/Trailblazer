//=======================================================================
// NavTurning.Frame.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System.Runtime.CompilerServices;
using FixedMathSharp;

namespace Trailblazer.Navigation.Turning;

/// <content>Stages one voluntary turn and reconciles it with the host's accepted pose.</content>
public partial class NavTurning
{
    private TurnStep _step;
    private FixedQuaternion _nextTarget;
    private FixedQuaternion _proposal;
    private StandaloneTurnFrame _frame;

    internal bool NavigatorOwned { get; set; }

    /// <summary>Whether a proposal, including an idle step, awaits acceptance or abort.</summary>
    public bool IsTurnPrepared => _step != TurnStep.None;

    /// <summary>
    /// Proposes a voluntary rotation from committed snapshots. Returns the input rotation when idle.
    /// Finish every standalone step with <see cref="LateSimulate(FixedQuaternion)"/> or <see cref="AbortTurn"/>.
    /// </summary>
    public FixedQuaternion Simulate(
        Vector3d position, Vector3d lastPosition, Vector3d forward, FixedQuaternion rotation)
    {
        BeginStep(rotation);
        Prepare(position, lastPosition, forward, rotation, default, false);
        return _proposal;
    }

    /// <summary>
    /// Stages voluntary facing for one frame without changing either request until commit.
    /// Supply the accepted pose and forward vector from the start of the step.
    /// </summary>
    /// <remarks>
    /// A nonzero world-space <paramref name="facing"/> overrides active and buffered turns.
    /// Otherwise <paramref name="travelHeading"/> can start a turn when both slots are free.
    /// Supply voluntary travel before speed limiting, excluding passive carry. Omit it for strafing.
    /// A zero configured rate holds frame aim without replacing requests.
    /// Compose the proposal with any platform delta in that order and pass the resolved
    /// orientation to <see cref="LateSimulate(FixedQuaternion)"/>. Call <see cref="AbortTurn"/> if submission fails.
    /// </remarks>
    public FixedQuaternion Simulate(
        Vector3d position, Vector3d lastPosition, Vector3d forward, FixedQuaternion rotation,
        Vector3d? facing, Vector3d travelHeading = default)
    {
        BeginStep(rotation);
        var direction = facing.GetValueOrDefault();
        bool explicitFacing = direction != Vector3d.Zero;
        if (!explicitFacing && CanStartAutomaticTurn)
            direction = travelHeading;
        Prepare(position, lastPosition, forward, rotation, direction, explicitFacing);
        return _proposal;
    }

    private void BeginStep(in FixedQuaternion rotation)
    {
        RequireStandalone();
        RequireNoProposal();
        ChronicleGuard.ThrowIfArgument(rotation == FixedQuaternion.Zero, nameof(rotation),
            "Supply a nonzero rotation for the committed pose.");
        _frame.Capture(RequireContext());
    }

    /// <summary>
    /// Commits the actual nonzero orientation for this fixed step. The caller owns the pose.
    /// A blocked turn remains active and its successor waits.
    /// </summary>
    public void LateSimulate(FixedQuaternion acceptedRotation) =>
        LateSimulate(acceptedRotation, acceptedTurnProposal: false);

    /// <summary>Commits a spatial turn through a host with a lossy rotation format.</summary>
    /// <remarks>Supply the actual rotation. Set <paramref name="acceptedTurnProposal"/> only when the
    /// host accepted the exact encoded proposal and no additional rotation intervened.</remarks>
    public void LateSimulate(FixedQuaternion acceptedRotation, bool acceptedTurnProposal)
    {
        RequireStandalone();
        ChronicleGuard.ThrowIfTrue(!IsTurnPrepared, message: "Prepare a turn before committing it.");
        _frame.Validate(RequireContext());
        ChronicleGuard.ThrowIfArgument(acceptedRotation == FixedQuaternion.Zero, nameof(acceptedRotation),
            "The accepted rotation must be nonzero.");
        Accept(acceptedRotation, acceptedTurnProposal);
    }

    /// <summary>Discards an outstanding standalone proposal, even after the clock advances.</summary>
    public void AbortTurn()
    {
        RequireStandalone();
        Discard();
    }

    private void RequireStandalone() =>
        ChronicleGuard.ThrowIfTrue(NavigatorOwned || _collision.Evaluating,
            message: "Step standalone turns outside callbacks. Step Navigator-owned turns through the Navigator.");

    private void RequireNoProposal() =>
        ChronicleGuard.ThrowIfTrue(IsTurnPrepared,
            message: "Commit or abort the prepared turn before changing turn intent or recording state.");

    internal void Discard()
    {
        _step = TurnStep.None;
    }

    internal FixedQuaternion Proposal => _proposal;

    internal bool HasCollision => _collision.Armed;

    internal bool IsIdle => TargetReached && !HasPendingTurn && !_collision.Armed;

    internal void PrepareIdle(in FixedQuaternion rotation)
    {
        _proposal = rotation;
        _step = TurnStep.Idle;
    }

    // The Navigator validates the frame and clock even when it has no motor.
    internal void Prepare(in Vector3d position, in Vector3d lastPosition,
        Vector3d forward, in FixedQuaternion rotation, Vector3d direction, bool explicitFacing, bool horizontal = false)
    {
        _proposal = rotation;
        _step = CanTurn
            ? ChooseStep(position, lastPosition, forward, direction, explicitFacing, horizontal)
            : TurnStep.Idle;
    }

    private TurnStep ChooseStep(in Vector3d position, in Vector3d lastPosition, Vector3d forward,
        Vector3d direction, bool explicitFacing, bool horizontal)
    {
        if (TryCheckAlignment(forward, direction, TurnSettings.MinimumTurnDegrees, out bool aligned)
            && (explicitFacing || !aligned))
            return Settings.AcceptsFrameAim ? Aim(direction, explicitFacing, aligned) : TurnStep.Idle;

        if (!TargetReached)
        {
            Propose(TargetRotation, _requests.ActiveRate);
            return TurnStep.Active;
        }

        if (_requests.PendingTarget is FixedQuaternion waiting)
        {
            _nextTarget = waiting;
            Propose(waiting, _requests.PendingRate);
            return TurnStep.Start;
        }

        return _collision.Armed && Settings.AcceptsFrameAim
            ? EvaluateTravel(position, lastPosition, forward, horizontal) : TurnStep.Idle;
    }

    private TurnStep EvaluateTravel(in Vector3d position, in Vector3d lastPosition, Vector3d forward, bool horizontal)
    {
        var travel = _collision.Travel != default ? _collision.Travel : position - lastPosition;
        if (horizontal)
            travel.Y = default;
        // A vertical-only impact on a walker must not reappear on a later flight.
        if (travel == default)
            return horizontal ? TurnStep.ConsumeCollision : TurnStep.Idle;
        return ConsiderCollision(travel, forward);
    }

    private TurnStep Aim(Vector3d direction, bool explicitFacing, bool aligned)
    {
        _nextTarget = FixedQuaternion.FromDirection(direction);
        if (aligned)
            return TurnStep.Aligned;
        Propose(_nextTarget, default);
        return explicitFacing ? TurnStep.Retarget : TurnStep.Start;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Propose(FixedQuaternion target, Fixed64 fraction)
    {
        // Overrides are per-step fractions even when the live mode changes.
        if (fraction == Fixed64.Zero)
        {
            if (Settings.Mode == TurnMode.AngularSpeed)
            {
                _proposal = AdvanceAngle(_proposal, target, Settings.Rate * DeltaTime);
                return;
            }
            fraction = Settings.Fraction(DeltaTime);
        }
        Interpolate(target, fraction);
    }

    private void Interpolate(FixedQuaternion target, Fixed64 fraction)
    {
        // Avoid trigonometric drift on both exact endpoints.
        if (fraction == Fixed64.One)
        {
            _proposal = target;
            return;
        }
        if (fraction == Fixed64.Zero)
            return;
        if (fraction < ResolutionFraction)
        {
            var remaining = FixedQuaternion.Angle(_proposal, target);
            // A tiny positive fraction can still finish the final snap.
            if (remaining <= TurnSettings.ArrivalDegrees)
            {
                _proposal = target;
                return;
            }
            if (FixedMath.DegToRad(remaining) * fraction <= Fixed64.FromRaw(1))
                return;
        }

        var next = FixedQuaternion.Slerp(Canonical(_proposal), Canonical(target), fraction);
        _proposal = FixedQuaternion.Angle(next, target) <= TurnSettings.ArrivalDegrees ? target : next;
    }

    // Slerp works with half angles. Below a single raw bit of rotation its
    // sine ratio can change the quaternion magnitude without changing facing.
    // Outside the arrival tolerance only tiny fractions need the extra check.
    private static readonly Fixed64 ResolutionFraction = Fixed64.FromRaw(2) / TurnSettings.ArrivalRadians;

    private static FixedQuaternion AdvanceAngle(FixedQuaternion current, FixedQuaternion target, Fixed64 limit)
    {
        if (limit <= Fixed64.FromRaw(1))
            return current;

        // The relative quaternion gives both the shortest axis and half-angle.
        // Step around that axis directly to avoid accumulating Slerp fraction error.
        current = Canonical(current);
        var delta = current.Conjugate() * Canonical(target);
        if (delta.W < Fixed64.Zero)
            delta = -delta;
        var axis = new Vector3d(delta.X, delta.Y, delta.Z);
        Vector3d.TryGetMagnitude(axis, out var sine);
        var remaining = FixedMath.Atan2(sine, delta.W) * Fixed64.Two;
        if (limit >= remaining)
            return target;
        return (current * FixedQuaternion.FromAxisAngle(axis, limit)).Normalized;
    }

    // At a half turn both arcs have equal length. Pick the same representative
    // for q and -q so a host's choice of quaternion sign cannot decide the arc.
    private static FixedQuaternion Canonical(FixedQuaternion rotation)
    {
        var sign = rotation.W;
        if (sign == Fixed64.Zero)
            sign = rotation.X;
        if (sign == Fixed64.Zero)
            sign = rotation.Y;
        if (sign == Fixed64.Zero)
            sign = rotation.Z;
        return sign < Fixed64.Zero ? -rotation : rotation;
    }

    private TurnStep ConsiderCollision(Vector3d delta, Vector3d forward)
    {
        if (Vector3d.CompareMagnitudeSquared(delta,
                new Vector3d(_collision.MinimumTravel(FrameRate), default, default)) < 0)
            return TurnStep.Idle;

        if (!_collision.Allows(RequireContext(), NavigatorOwned, _frame) || !_collision.Armed || !CanStartAutomaticTurn)
            return TurnStep.Idle;
        if (!NeedsTurn(forward, delta))
            return TurnStep.ConsumeCollision;

        _nextTarget = FixedQuaternion.FromDirection(delta);
        return TurnStep.BufferCollision;
    }

    internal void Accept(in FixedQuaternion accepted, bool acceptedTurnProposal = false)
    {
        var step = _step;
        Discard();
        if (step == TurnStep.Idle)
            return;

        if (step != TurnStep.Active)
        {
            _requests.Commit(step, _nextTarget, ref _collision);
            if (step < TurnStep.Idle)
                return;
        }

        // Snap only proposals. A host that rejects even the last small step
        // must keep the active target ahead of its successor.
        if (Reached(accepted, step, acceptedTurnProposal))
            StopTurn();
    }

    private bool Reached(in FixedQuaternion accepted, TurnStep step, bool acceptedTurnProposal)
    {
        if (accepted == _proposal || accepted == -_proposal)
            return ProposedGoal(step);

        // A transform may round a final proposal away from the exact goal,
        // or carry an intermediate proposal onto it. Check both witnesses.
        return (acceptedTurnProposal && ProposedGoal(step))
            || FixedQuaternion.Angle(accepted, TargetRotation) == Fixed64.Zero;
    }

    private bool ProposedGoal(TurnStep step) =>
        step == TurnStep.Aligned || _proposal == TargetRotation || _proposal == -TargetRotation;
}
