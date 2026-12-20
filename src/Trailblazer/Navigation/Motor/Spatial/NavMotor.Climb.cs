//=======================================================================
// NavMotor.Climb.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <content>Proposes a host-authorized grip and commits it against accepted motion and support.</content>
public partial class NavMotor
{
    private ClimbAffordanceSnapshot _grip;
    private bool _pendingMantle;
    private bool _slip;
    private bool _detach;

    /// <summary>Whether the open traversal uses a proposed grip. A detach can still release it at commit.</summary>
    public bool HasPendingClimb { get; private set; }

    private void PrepareClimb(in TrekRequest request)
    {
        if (!request.IsRequestingClimb || ClimbModule is not { IsEnabled: true, CanClimb: true } climb
            || IsInLiquid || CurrentState.Medium == TraversalMedium.Unknown)
            return;

        // A host may rebind the next sample. Only this resolver can approve its own evidence.
        var validate = climb.ValidateActiveMantleWithHost;
        try
        {
            if (climb.ClimbResolver is { } resolver && resolver.TryResolveClimbAffordance(request, CurrentState, out _grip)
                && _grip.Kind is ClimbAffordanceKind.Ladder or ClimbAffordanceKind.Ledge or ClimbAffordanceKind.Surface)
            {
                HasPendingClimb = climb.IsClimbing ? CanContinueGrip(climb) : _grip.CanStartClimb;
                if (HasPendingClimb && climb.IsClimbing)
                    PrepareGripAction(request, climb.IsMantling, validate, resolver);
            }
        }
        catch
        {
            // A failed clearance query must never leave a committable proposal.
            ClearTraversalFrame();
            throw;
        }
        _slip = climb.IsClimbing && !HasPendingClimb;
    }

    private bool CanContinueGrip(ClimbLocomotion climb)
    {
        if (!_grip.CanContinueClimb || !ClimbControl.SameGrip(_grip.Kind, _grip.AffordanceId, _grip.Lifetime,
            climb.ActiveClimbKind, climb.AttachmentId, climb.Lifetime))
            return false;

        // Named anchors can move and rotate. An anonymous grip must remain within one step.
        if (!_grip.AffordanceId.HasValue && !MatchesAnonymousGrip(climb))
            return false;
        // OffersExit proves the sample has a target. The host can clear the
        // retained one. Compare values directly without initializing a comparer.
        return !climb.IsMantling || (OffersExit && climb.MantleTargetPosition is Vector3d pinned
            && _grip.MantleTargetPosition.GetValueOrDefault() == pinned);
    }

    private bool MatchesAnonymousGrip(ClimbLocomotion climb)
    {
        var reach = climb.ClimbStartTolerance + climb.MaxClimbSpeed * DeltaTime;
        return CompatibleAxis(climb.AttachedSurfaceNormal, _grip.SurfaceNormal)
            && CompatibleAxis(climb.AttachedUpDirection, _grip.UpDirection)
            && Vector3d.CompareDistanceSquared(_grip.AttachmentPoint, climb.AttachmentPoint,
                default, new Vector3d(reach, default, default)) <= 0;
    }

    private static bool CompatibleAxis(Vector3d previous, Vector3d next) =>
        previous == next || previous == default || next == default || Vector3d.CompareProjection(previous, default, next) > 0;

    private bool OffersExit => ClimbControl.CanMantle(_grip.Kind, _grip.AllowMantle) && _grip.MantleTargetPosition.HasValue;

    private bool WantsMantle(in TrekRequest request) =>
        OffersExit && request.Rate != TrekRate.Stationary
        && Vector3d.CompareProjection(request.Direction, default, _grip.UpDirection == default ? Vector3d.Up : _grip.UpDirection) > 0;

    private void PrepareGripAction(in TrekRequest request, bool mantling, bool validate, IClimbAffordanceResolver resolver)
    {
        _detach = !mantling && _grip.AllowDetachJump && request.IsRequestingJump
            && request.CanAffordJump && HasLaunchAllowance;
        if (_detach || (!mantling && !WantsMantle(request)))
            return;

        // Check clearance before sending a target to the host, including the last supported step.
        if (validate && !ApprovesMantle(resolver))
            HasPendingClimb = false;
        else
            _pendingMantle = true;
    }

    private Vector3d ResolveClimbForces(in TrekRequest request, Vector3d? approachTarget)
    {
        var climb = ClimbModule!;
        _preparedControl = true;

        if (_pendingMantle)
        {
            // Mantles follow a cleared root segment, independent of foot steering and ladder gravity.
            _forceOutput = default;
            return StepMantle(request.Origin, climb);
        }

        var desired = GetClimbVelocity(request);
        _forceOutput = desired.ClampMagnitude(ClimbSpeedLimit(climb, desired));
        var correction = ResolveApproachCorrection(request, approachTarget);
        _forceOutput.Y -= FlightControl.ResidualGravity(Handler.Forces.Gravity * DeltaTime, climb.GravityCompensationWhileClimbing);
        if (_detach)
            PrepareLaunch(correction);
        return correction;
    }

    private Fixed64 ClimbSpeedLimit(ClimbLocomotion climb, Vector3d direction)
    {
        var velocity = Handler.Move.FrameVelocity;
        var current = climb.IsClimbing && velocity != default && Vector3d.CompareProjection(velocity, default, direction) > 0
            ? velocity.Magnitude : Fixed64.Zero;
        return ClimbControl.SpeedLimit(climb.MaxClimbSpeed, climb.MaxClimbAcceleration, DeltaTime, current);
    }

    private Vector3d StepMantle(Vector3d origin, ClimbLocomotion climb)
    {
        var target = _grip.MantleTargetPosition.GetValueOrDefault();
        if (!Vector3d.TrySubtract(target, origin, out var offset) || !offset.TryGetMagnitudeCeiling(out var length))
        {
            ClearTraversalFrame();
            throw new OverflowException("The mantle destination is outside the representable volume.");
        }

        if (climb.MaxClimbSpeed <= Fixed64.Zero || climb.MaxClimbAcceleration <= Fixed64.Zero)
            return default;
        var speed = ClimbSpeedLimit(climb, offset);
        var travel = FixedMath.Max(Fixed64.MinIncrement, speed * DeltaTime);
        if (length <= travel)
            return offset;

        return ScaleMantleStep(offset, length, travel);
    }

    private static Vector3d ScaleMantleStep(Vector3d offset, Fixed64 length, Fixed64 travel)
    {
        Fixed64.TryMultiplyDivide(offset.X, travel, length, out var x);
        Fixed64.TryMultiplyDivide(offset.Y, travel, length, out var y);
        Fixed64.TryMultiplyDivide(offset.Z, travel, length, out var z);
        var step = new Vector3d(x, y, z);
        if (Vector3d.CompareMagnitudeSquared(step, new Vector3d(travel, default, default)) > 0)
            step -= Vector3d.Sign(step) * Fixed64.MinIncrement;
        if (step != default)
            return step;

        // Rounding can erase a one-unit diagonal. Advance one raw unit on the dominant axis.
        var unit = Vector3d.Sign(offset) * Fixed64.MinIncrement;
        if (offset.X.Abs() >= FixedMath.Max(offset.Y.Abs(), offset.Z.Abs()))
            return new Vector3d(unit.X, default, default);
        return offset.Y.Abs() >= offset.Z.Abs()
            ? new Vector3d(default, unit.Y, default)
            : new Vector3d(default, default, unit.Z);
    }

    private Vector3d GetClimbVelocity(in TrekRequest frameRequest)
    {
        if (frameRequest.Rate == TrekRate.Stationary)
            return Vector3d.Zero;

        ClimbLocomotion climbModule = ClimbModule!;
        if (_grip.UpDirection == Vector3d.Up && frameRequest.Direction == Vector3d.Up)
            return new Vector3d(default, climbModule.MaxClimbSpeed, default);
        Vector3d upAxis = _grip.UpDirection != Vector3d.Zero
            ? _grip.UpDirection.Normalized
            : Vector3d.Up;
        Vector3d outwardNormal = _grip.SurfaceNormal != Vector3d.Zero
            ? _grip.SurfaceNormal.Normalized
            : Vector3d.Backward;
        Vector3d lateralAxis = Vector3d.Cross(upAxis, outwardNormal);
        if (lateralAxis == Vector3d.Zero)
            lateralAxis = Vector3d.Cross(Vector3d.Up, outwardNormal);
        if (lateralAxis == Vector3d.Zero)
            lateralAxis = Vector3d.Right;
        lateralAxis = lateralAxis.Normalized;

        Fixed64 verticalAmount = ClimbControl.AlongAxis(Vector3d.Dot(frameRequest.Direction, upAxis),
            _grip.AllowDescent);

        Fixed64 lateralAmount = climbModule.AllowLateralTraverse && _grip.AllowLateralTraverse
            ? Vector3d.Dot(frameRequest.Direction, lateralAxis)
            : Fixed64.Zero;

        Vector3d climbDirection = (upAxis * verticalAmount) + (lateralAxis * lateralAmount);
        Fixed64 inputMagnitude = FixedMath.Clamp01(climbDirection.Magnitude);
        if (inputMagnitude <= Fixed64.Zero)
            return Vector3d.Zero;

        return climbDirection.Normalized * (climbModule.MaxClimbSpeed * inputMagnitude);
    }

    private void CommitClimb(Vector3d position, Launch launch)
    {
        var climb = ClimbModule!;
        if (!HasPendingClimb || launch is Launch.Detach or Launch.HorizontalDetach || IsInLiquid
            || CurrentState.Medium == TraversalMedium.Unknown)
        {
            _slip |= _pendingMantle;
            _pendingMantle = false;
            climb.ClearState();
            return;
        }

        if (!climb.IsClimbing)
        {
            Handler.ResetJumpCounter();
            if (IsFalling)
                Handler.Fall.ClearState();
        }
        climb.ApplyClimbSnapshot(_grip);
        climb.IsClimbing = true;
        climb.IsMantling = _pendingMantle;
        if (!_pendingMantle)
            return;

        if (HasWalkableSupport && position == _grip.MantleTargetPosition.GetValueOrDefault())
            climb.ClearState();
    }

    private bool ApprovesMantle(IClimbAffordanceResolver resolver) =>
        resolver is IActiveMantleValidator validator
        && validator.TryValidateActiveMantle(CurrentState,
            new ActiveMantleState(_grip.Kind, _grip.AffordanceId, _grip.AttachmentPoint, _grip.SurfaceNormal,
                _grip.UpDirection, _grip.MantleTargetPosition.GetValueOrDefault(), _grip.Lifetime), out var result)
        && result.CanContinueMantle;
}
