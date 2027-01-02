//=======================================================================
// Navigator.Motion.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Runtime.CompilerServices;
using FixedMathSharp;

namespace Trailblazer.Navigation;

/// <content>Queues motor and platform motion and reports accepted displacement to turning.</content>
public abstract partial class Navigator
{
    private void PrepareMotion(in NavigatorFrame frame, Fixed64 maxDistance)
    {
        Vector3d heading = IsGuided ? PrepareGuidance(frame) : Vector3d.Zero;
        _frameRequest.SetTransientState(
             origin: Position,
             footPosition: FootPosition,
             rotation: Rotation,
             direction: IsGuided ? heading : null
        );

        if (_motor != null)
            PrepareMotor(frame);
        else
            PrepareHostMotion(frame, maxDistance);

        if (IsGuided && Steering!.LastMovementStatus.HasValue)
            _frameRequest.Direction = Steering.TargetDirection;
        if (_turning != null)
            PrepareFrameTurn();
    }

    private void PrepareMotor(in NavigatorFrame frame)
    {
        MaskUnsupportedNavigationRequests();
        // A hold belongs to this traversal only. Keep the trek's speed for the next step and for saves.
        var request = _frameRequest;
        if (_selectGuidedSpeed != null && IsGuided)
        {
            request.Speed = GuidedSpeed.Select(_selectGuidedSpeed, request.Direction, request.Speed, frame, _context!);
            // StopMove can still retire the leg from inside host code.
            ChronicleGuard.ThrowIfTrue(!IsGuided, message: "The trek ended during speed selection.");
        }

        // The initialized, idle motor belongs to this Navigator. Duplicate
        // preparation was rejected before guidance could advance.
        Motor!.Simulate(
            request,
            IsGuided && !Steering!.PendingTransition.HasValue
                ? Steering!.ApproachTarget : null,
            out Vector3d locomotionDisplacement,
            out Vector3d platformDisplacement,
            out FixedQuaternion platformRotationDelta,
            IsGuided ? Steering!.Travel : default);
        AddLocomotionDisplacement(locomotionDisplacement);
        AddPositionDelta(platformDisplacement);
        ApplyRotationDelta(platformRotationDelta);
    }

    /// <summary>
    /// Reports the last accepted motion excluding the external contribution supplied at commitment.
    /// </summary>
    public virtual void NotifyCollision()
    {
        NotifyCollision(_position - _lastPosition - _lastExternal);
    }

    /// <summary>Reports the accepted displacement that should influence facing, such as a push excluding platform carry.</summary>
    public void NotifyCollision(Vector3d acceptedDisplacement)
    {
        if (IsActive)
            Turning?.NotifyCollision(acceptedDisplacement);
    }

    /// <summary>
    /// Queues an additional world-space displacement for the next <see cref="LateSimulate"/>.
    /// </summary>
    /// <remarks>
    /// The base commit includes this external displacement in velocity but excludes it when confirming a jump.
    /// The supplied value is already a displacement; no timestep or inverse-mass conversion is applied here.
    /// </remarks>
    /// <param name="delta">
    /// The vector representing the positional change to apply. If the vector is <see cref="Vector3d.Zero"/>, no change is made.
    /// </param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void AddPositionDelta(Vector3d delta)
    {
        if (delta == Vector3d.Zero) return;

        BeginQueuedMotion();
        _positionDelta += delta;
    }

    /// <summary>
    /// Applies the specified rotation delta to the current rotation state.
    /// </summary>
    /// <param name="delta">
    /// The rotation delta to apply. <see cref="FixedQuaternion.Identity"/> has no effect.
    /// </param>
    /// <exception cref="ArgumentException">The delta or the accumulated delta is zero.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void ApplyRotationDelta(FixedQuaternion delta)
    {
        if (delta == FixedQuaternion.Identity) return;

        FixedQuaternion accumulated = _rotationDelta * delta;
        ChronicleGuard.ThrowIfArgument(accumulated == FixedQuaternion.Zero, nameof(delta),
            "The rotation delta must compose to a nonzero quaternion.");
        BeginQueuedMotion();
        _rotationDelta = accumulated;
    }

    /// <summary>
    /// Queues a world-space locomotion displacement for the next <see cref="LateSimulate"/>.
    /// </summary>
    /// <remarks>
    /// The supplied displacement is in world units, not a velocity change, force, or impulse.
    /// Motor traversal has already applied the fixed timestep; do not apply another timestep or inverse-mass conversion.
    /// </remarks>
    /// <param name="displacement">The locomotion displacement to add. Zero has no effect.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void AddLocomotionDisplacement(Vector3d displacement)
    {
        if (displacement == Vector3d.Zero) return;

        BeginQueuedMotion();
        _locomotionDisplacement += displacement;
    }

    private void BeginQueuedMotion()
    {
        ChronicleGuard.ThrowIfTrue(_motionPhase >= MotionPhase.Committing,
            message: "Queue motion outside a commit callback.");
        _motionConsumed = false;
    }
}
