//=======================================================================
// NavMotor2D.Climb.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using FixedMathSharp.Geometry;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <content>Prepares one side-view grip, detach or ledge exit and reconciles the accepted segment.</content>
public sealed partial class NavMotor2D
{
    internal bool GripPrepared { get; private set; }
    private bool _pendingMantle;
    private bool _lostGrip;
    private bool _horizontalDetach;
    private bool _resolvingClimb;

    private bool TryPrepareClimb(in TrekRequest2D input, out Vector2d target)
    {
        target = default;
        if ((_capabilities & TraversalCapability.Climb) == 0
            || Handler.Climb is not { IsEnabled: true, CanClimb: true } climb)
            return false;

        var direction = input.Rate == TrekRate.Stationary ? default : input.ClimbDirection.GetValueOrDefault();
        bool detach = false;
        bool resolved = climb.ClimbResolver is { } resolver && TryResolveGrip(climb, resolver, input, direction, out detach);
        // The resolver can reset the world even when it declines the grip.
        ValidatePreparedFrame();
        if (!resolved)
        {
            _lostGrip = climb.IsClimbing;
            return false;
        }

        ref readonly var sample = ref climb.Sample;
        GripPrepared = true;
        PreparedFacing = sample.FaceRight ? Vector2d.Right : -Vector2d.Right;
        _preparedVertical = default;
        if (detach)
            target = PrepareDetach();
        else if (_pendingMantle)
            target = StepClimb(climb, sample.MantleTargetPosition.GetValueOrDefault(), Fixed64.One);
        else
            target = PrepareClimbTravel(climb, sample, direction);
        return true;
    }

    private bool TryResolveGrip(ClimbLocomotion2D climb, IClimbAffordanceResolver2D resolver,
        in TrekRequest2D input, Fixed64 direction, out bool detach)
    {
        // Both host callbacks run before a request exists. Guard the entire sample against reentry.
        detach = false;
        _resolvingClimb = true;
        try
        {
            if (!resolver.TryResolveClimbAffordance(Pose, out climb.Sample) || !climb.Sample.Admits(climb, Pose.Center))
                return false;
            if (!climb.IsClimbing)
                return true;

            ref readonly var sample = ref climb.Sample;
            // Detaching wins over starting a mantle. A pinned exit already owns the step.
            if (!climb.IsMantling)
            {
                detach = sample.AllowDetachJump && AllowsLaunch(input);
                if (detach || direction <= Fixed64.Zero || Pose.Center != sample.Top
                    || !ClimbControl.CanMantle(sample.Kind, sample.MantleTargetPosition.HasValue))
                    return true;
            }

            if (climb.ValidateActiveMantleWithHost && !ApprovesMantle(resolver, sample))
                return false;
            _pendingMantle = true;
            return true;
        }
        finally
        {
            _resolvingClimb = false;
        }
    }

    private bool ApprovesMantle(IClimbAffordanceResolver2D resolver, in ClimbAffordanceSnapshot2D sample) =>
        resolver is IActiveMantleValidator2D validator
        && validator.TryValidateActiveMantle(CurrentState, new ActiveMantleState2D(sample), out var result)
        && result.CanContinueMantle;

    private Vector2d PrepareClimbTravel(ClimbLocomotion2D climb, in ClimbAffordanceSnapshot2D sample,
        Fixed64 direction)
    {
        var amount = ClimbControl.AlongAxis(direction, sample.AllowDescent);
        // Within an end cap never reverse input just to reach the end of the segment.
        if (amount == Fixed64.Zero || (amount > Fixed64.Zero ? Pose.Center.Y > sample.Top.Y : Pose.Center.Y < sample.Bottom.Y))
            return Pose.Center;
        return StepClimb(climb, amount > Fixed64.Zero ? sample.Top : sample.Bottom, amount.Abs());
    }

    private Vector2d StepClimb(ClimbLocomotion2D climb, Vector2d end, Fixed64 amount)
    {
        if (!Vector2d.TrySubtract(end, Pose.Center, out var offset) || !offset.TryGetMagnitudeCeiling(out var length))
            throw new OverflowException("The climb destination is outside the representable plane.");
        if (length == Fixed64.Zero)
            return Pose.Center;

        // Only forward travel on this grip can supply momentum. Entry and reversals start from rest.
        var delta = _context.DeltaTime;
        var speed = Multiply(climb.MaxClimbSpeed, amount);
        var current = climb.IsClimbing && Velocity != default && Vector2d.CompareProjection(Velocity, default, offset) > 0
            ? Velocity.Magnitude : Fixed64.Zero;
        var limit = ClimbControl.SpeedLimit(speed, climb.MaxClimbAcceleration, delta, current);
        var travel = FixedMath.Max(Fixed64.MinIncrement, Multiply(limit, delta));
        return Add(Pose.Center, LimitStep(offset, length, travel));
    }

    private Vector2d PrepareDetach()
    {
        var jump = Handler.Jump!;
        var normal = new Vector3d(-PreparedFacing.X, default, default);
        var axis = ClimbControl.DetachDirection(Vector3d.Up, normal, jump.PerpendicularJumpAmount);
        var direction = new Vector2d(axis.X, axis.Y);
        var velocity = direction * Handler.Profile.Settings.JumpSpeed;
        // Classify the representable step. An impulse can round to horizontal or disappear entirely.
        var step = velocity * _context.DeltaTime;
        if (step == Vector2d.Zero)
            return Pose.Center;
        _horizontalDetach = step.Y == Fixed64.Zero;
        _preparedVertical = _horizontalDetach ? default : velocity.Y;
        _preparedJump = true;
        _launch = (direction, velocity.X, default);
        return Add(Pose.Center, step);
    }

    private void CommitClimb(ClimbLocomotion2D climb, Vector2d target, in NavigationMotionResult2D result,
        Fixed64 vertical)
    {
        var accepted = result.Accepted.Center;
        if (!GripPrepared)
        {
            climb.State = default;
            return;
        }

        var grip = new ClimbState2D
        {
            Kind = climb.Sample.Kind,
            AffordanceId = climb.Sample.AffordanceId,
            Lifetime = climb.Sample.Lifetime,
            MantleTargetPosition = _pendingMantle ? climb.Sample.MantleTargetPosition : null
        };
        if (_preparedJump)
        {
            // An upward correction alone cannot spend a horizontal launch.
            _preparedJump = _horizontalDetach
                ? (accepted.X - Pose.Center.X).Sign() == _launch.Direction.X.Sign()
                : vertical > Fixed64.Zero;
            climb.State = accepted == Pose.Center ? grip : default;
        }
        else
        {
            bool exited = grip.MantleTargetPosition == accepted
                && result.Condition.HasWalkableSupport(_minimumSupportNormalDot);
            _lostGrip = !exited && !IsOnSegment(Pose.Center, target, accepted);
            if (_pendingMantle && Handler.Water?.IsInLiquid == true)
                _lostGrip = true;
            if (_lostGrip)
                _pendingMantle = false;
            climb.State = exited || _lostGrip ? default : grip;
        }
    }

    internal static bool IsOnSegment(Vector2d start, Vector2d end, Vector2d point) =>
        point == start || point == end || new FixedSegment2d(start, end)
            .TryGetUniqueIntersection(new FixedSegment2d(point, point), out _);
}
