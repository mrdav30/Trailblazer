//=======================================================================
// NavMotor.Velocity.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <content>Computes directional speed limits and applies acceleration, friction and ground constraints.</content>
public partial class NavMotor
{
    /// <summary>
    /// Determines the desired velocity based on input direction, movement constraints, and traversal state.
    /// </summary>
    /// <returns>The computed velocity vector that the object should move toward.</returns>
    private Vector3d GetDesiredVelocity(in TrekRequest frameRequest)
    {
        var target = _preparedControl ? GetSteeringVelocity(frameRequest, flying: false) : Vector3d.Zero;
        if (IsInLiquid)
            return target;

        if (Handler.Move.ModifySpeedOnSlope && IsOnSlope(FrameSlopeAngle))
            target *= Handler.Move.SlopeSpeedMultiplier.Evaluate(FrameSlopeAngle);
        return ApplyGroundVelocityConstraints(WithGroundTransfer(target));
    }

    private Vector3d GetSteeringVelocity(in TrekRequest request, bool flying)
    {
        if (request.Direction == Vector3d.Zero || request.Speed == TrekSpeed.Stationary)
            return default;

        if (!request.TryGetRotation(out var rotation))
            return LocalTarget(request.Direction, request.Speed, flying);

        var basis = SteeringBasis(rotation, !flying && !IsInLiquid);
        var local = Fixed3x3.InverseTransformDirection(basis, request.Direction);
        return Fixed3x3.TransformDirection(basis, LocalTarget(local, request.Speed, flying));
    }

    private static Fixed3x3 SteeringBasis(FixedQuaternion rotation, bool horizontal)
    {
        if (!horizontal || (rotation.X == Fixed64.Zero & rotation.Z == Fixed64.Zero))
            return rotation.ToMatrix3x3();

        // Only Water and Fly steer in all three axes. A pitched walker still
        // moves on XZ before support-plane response, regardless of visual roll.
        var forward = HorizontalForward(rotation);
        return new Fixed3x3(new Vector3d(forward.Z, default, -forward.X), Vector3d.Up, forward);
    }

    private static Vector3d HorizontalForward(FixedQuaternion rotation)
    {
        var basis = rotation.ToMatrix3x3();
        var forward = new Vector3d(basis.M31, default, basis.M33).Normalized;
        if (forward != Vector3d.Zero)
            return forward;

        // At a vertical pole the actor's right axis still defines horizontal facing.
        return new Vector3d(-basis.M13, default, basis.M11).Normalized;
    }

    /// <summary>Gets the horizontal target speed in units per second for actor-local input.</summary>
    /// <remarks>
    /// Includes stick magnitude, directional limits, air control, the actor's speed effect and swim drag.
    /// Uses the prepared walking, swimming or flight mode during a traversal, otherwise the accepted mode,
    /// before slope response, friction, acceleration and collision resolution.
    /// Read accepted velocity for actual progress.
    /// </remarks>
    public Fixed64 GetHorizontalTargetSpeed(Vector3d localDirection, TrekSpeed speed)
    {
        var target = LocalTarget(localDirection, speed, TraversalInProgress ? HasPendingFlight : IsFlying);
        // An axial target is already a speed. Squaring and taking its root can lose raw units.
        if (target.X == Fixed64.Zero)
            return target.Z.Abs();
        if (target.Z == Fixed64.Zero)
            return target.X.Abs();
        return new Vector2d(target.X, target.Z).Magnitude;
    }

    private Vector3d LocalTarget(Vector3d input, TrekSpeed order, bool flying)
    {
        // Spend one budget across axes. A constrained component never enlarges the others.
        input = input.ClampMagnitude(Fixed64.One);
        if (flying)
            return FlightTarget(input, order);
        if (IsInLiquid)
            return SwimTarget(input, order);

        var move = Handler.Move;
        if (!move.IsEnabled)
            return default;

        var speed = move.Speeds.Resolve(order);
        var longitudinal = input.Z < Fixed64.Zero ? move.MaxBackwardsSpeed : speed;
        input.Y = Fixed64.Zero;
        var limit = HorizontalLimit(ref input, speed, longitudinal, move.MaxSidewaysSpeed);
        return input == default ? default : input * TrekSpeeds.ApplyMultiplier(limit * GetAirborneControlMultiplier(), SpeedMultiplier);
    }

    private Vector3d FlightTarget(Vector3d input, TrekSpeed order)
    {
        var fly = FlyModule!;
        if (!fly.IsEnabled || !fly.CanFly)
            return default;

        var speed = fly.Speeds.Resolve(order);
        var target = input * speed;
        if (fly.MaxHorizontalSpeed < speed)
        {
            var plane = new Vector2d(target.X, target.Z);
            if (Vector2d.CompareMagnitudeSquared(plane, new Vector2d(fly.MaxHorizontalSpeed, default)) > 0)
            {
                var limited = plane.Normalized * fly.MaxHorizontalSpeed;
                target.X = limited.X;
                target.Z = limited.Y;
            }
        }
        target.Y = FlightControl.VerticalSpeed(target.Y, fly.MaxAscendSpeed, fly.MaxDescendSpeed);
        return ApplySpeedEffect(target);
    }

    private Vector3d SwimTarget(Vector3d input, TrekSpeed order)
    {
        if (WaterModule is not { IsEnabled: true, CanSwim: true, IsSwimming: true } water)
            return default;

        var speed = water.Speeds.Resolve(order);
        var horizontal = HorizontalLimit(ref input, speed, speed, water.MaxSwimSidewaysSpeed);
        if (input == default)
            return default;
        var target = input * TrekSpeeds.ApplyMultiplier(horizontal, SpeedMultiplier);
        if (horizontal != speed && input.Y != Fixed64.Zero)
            target.Y = input.Y * TrekSpeeds.ApplyMultiplier(speed, SpeedMultiplier);
        return target * WaterControl.RetainedSpeed(water.WaterDragFactor);
    }

    private Vector3d ApplySpeedEffect(Vector3d velocity)
    {
        if (SpeedMultiplier == Fixed64.One)
            return velocity;

        return new Vector3d(
            TrekSpeeds.ApplyMultiplier(velocity.X, SpeedMultiplier),
            TrekSpeeds.ApplyMultiplier(velocity.Y, SpeedMultiplier),
            TrekSpeeds.ApplyMultiplier(velocity.Z, SpeedMultiplier));
    }

    private static Fixed64 HorizontalLimit(ref Vector3d input, Fixed64 speed, Fixed64 longitudinal, Fixed64 sideways)
    {
        // A collapsed ellipse is a line. Keep the original stick deflection on the permitted axis.
        if (sideways <= Fixed64.Zero)
            input.X = Fixed64.Zero;
        if (longitudinal <= Fixed64.Zero)
            input.Z = Fixed64.Zero;

        if (input.X == Fixed64.Zero)
            return FixedMath.Min(speed, longitudinal);
        if (input.Z == Fixed64.Zero)
            return FixedMath.Min(speed, sideways);
        if (speed <= longitudinal & speed <= sideways)
            return speed;

        // Intersect the horizontal ray with the ellipse. Fusing the ratio keeps a tiny
        // but positive lateral limit usable without saturating the axis ratio.
        var unit = new Vector2d(input.X, input.Z).Normalized;
        var denominator = new Vector2d(unit.X * longitudinal, unit.Y * sideways).Magnitude;
        // Preserve the ellipse's minimum radius against roundoff. This bounds the
        // fused quotient by the larger radius even when it is Fixed64.MaxValue.
        denominator = FixedMath.Max(denominator, FixedMath.Min(longitudinal, sideways));
        Fixed64.TryMultiplyDivide(longitudinal, sideways, denominator, out var radius);
        return FixedMath.Min(speed, radius);
    }

    private Vector3d GetSlidingVelocity(in TrekRequest request, SlideLocomotion slide)
    {
        Vector3d normal = CurrentState.SurfaceNormal;
        Vector3d downhill = new Vector3d(normal.X, Fixed64.Zero, normal.Z).Normalized;
        Vector3d across = new(-downhill.Z, Fixed64.Zero, downhill.X);
        Vector3d tangent = Vector3d.Cross(normal, across).Normalized;

        // Read intent on XZ. Only the support tangent may contribute vertical motion.
        var input = new Vector3d(request.Direction.X, default, request.Direction.Z);
        var control = Handler.Move.IsEnabled
            ? SlideSpeed.Control(Handler.Move.Speeds, request.Speed, SpeedMultiplier)
            : Fixed64.Zero;
        input = input.ClampMagnitude(Fixed64.One) * control;
        Fixed64 alignment = FixedMath.Clamp(Vector3d.Dot(input, downhill), -Fixed64.One, Fixed64.One);
        Fixed64 speed = FixedMath.Max(Fixed64.Zero, slide.SlidingSpeed);
        Fixed64 friction = FixedMath.Max(Fixed64.Zero, CurrentState.GroundState!.Value.SurfaceFriction);
        Fixed64 along = SlideSpeed.Downhill(speed, FixedMath.Clamp01(slide.SpeedControl), alignment, friction);
        Fixed64 lateral = SlideSpeed.Scale(speed, Vector3d.Dot(input, across) * slide.SidewaysControl, friction);
        return tangent * along + across * lateral;
    }

    private Fixed64 GetAirborneControlMultiplier()
    {
        if (IsOnSolid)
            return Fixed64.One;

        if (Handler.Fall.IsControlledDescending)
            return FixedMath.Clamp01(Handler.Fall.ControlledDescentControlMultiplier);

        if (IsJumping)
            return JumpModule!.JumpControlMultiplier;

        if (IsFalling)
            return Handler.Fall.FallControlMultiplier;

        return Fixed64.One;
    }

    private Vector3d WithGroundTransfer(Vector3d target)
    {
        // An explicit ground contribution follows the slope. Detached momentum bypasses steering.
        if (IsOnSolid && PlatformModule.MovementTransfer == MotionTransfer.PermaTransfer)
        {
            var transfer = PlatformModule.FramePlatformVelocity;
            target.X += transfer.X;
            target.Z += transfer.Z;
        }
        return target;
    }

    private Vector3d ApplyGroundVelocityConstraints(Vector3d desiredVelocity)
    {
        if (!IsOnSolid || desiredVelocity == Vector3d.Zero)
            return desiredVelocity;

        Fixed64 surfaceFriction = CurrentState.GroundState?.SurfaceFriction ?? Fixed64.Zero;
        desiredVelocity *= Fixed64.One - surfaceFriction;

        // Flat or host-defined "solid but no sampled normal" surfaces should preserve the raw ground vector.
        if (CurrentState.SurfaceNormal == Vector3d.Zero || CurrentState.SlopeAngle == Fixed64.Zero)
            return desiredVelocity;

        Vector3d sideways = Vector3d.Cross(Vector3d.Up, desiredVelocity);
        // The surface projection already owns the vertical sign, including
        // carrier-transfer velocity that opposes the original input direction.
        return Vector3d.Cross(sideways, CurrentState.SurfaceNormal).Normalized * desiredVelocity.Magnitude;
    }

    private bool TryApplyStationaryGroundFriction(Vector3d desiredDirection)
    {
        if (!IsOnSolid || desiredDirection != Vector3d.Zero)
            return false;

        Fixed64 friction = CurrentState.GroundState?.SurfaceFriction ?? Fixed64.Zero;
        if (friction <= Fixed64.Zero || _forceOutput == Vector3d.Zero)
            return false;

        _forceOutput *= Fixed64.One - friction;
        return true;
    }

    private void ApplyDesiredVelocity(Vector3d desiredVelocity)
    {
        if (desiredVelocity == _forceOutput)
            return;

        Fixed64 maxVelocityChange = GetMaxAcceleration(HasPendingFlight, false) * DeltaTime;
        Vector3d velocityChange = (desiredVelocity - _forceOutput).ClampMagnitude(maxVelocityChange);
        System.Diagnostics.Debug.Assert(
            IsOnSolid || _preparedControl,
            "ComputeMovementForces rejects limbo before desired velocity can be applied.");

        _forceOutput += velocityChange;
        if (IsOnSolid
            && !HasPendingFlight
            && (CurrentState.SurfaceNormal == Vector3d.Zero
                || CurrentState.SlopeAngle == Fixed64.Zero))
        {
            _forceOutput.Y = FixedMath.Min(_forceOutput.Y, Fixed64.Zero);
        }
    }

    /// <summary>
    /// Retrieves the maximum acceleration value based on the object’s current traversal state.
    /// </summary>
    /// <returns>The acceleration limit depending on whether the object is grounded, airborne, or swimming.</returns>
    public Fixed64 GetMaxAcceleration() => GetMaxAcceleration(IsFlying, IsClimbing);

    private Fixed64 GetMaxAcceleration(bool flying, bool climbing)
    {
        ChronicleGuard.ThrowIfTrue(
            !IsInitialized,
            message: "NavMotor must be initialized before querying max acceleration.");

        if (IsInLiquid)
            // Water brakes entry momentum even when the swimmer has no steering input.
            return WaterModule?.IsEnabled == true
                ? WaterModule.MaxSwimAcceleration
                : Handler.Move.MaxAirAcceleration;

        if (climbing)
            return ClimbModule!.IsEnabled && ClimbModule.CanClimb
                ? ClimbModule.MaxClimbAcceleration
                : Handler.Move.MaxAirAcceleration;

        if (flying)
            return FlyModule!.IsEnabled && FlyModule.CanFly
                ? FlyModule.MaxFlyAcceleration
                : Handler.Move.MaxAirAcceleration;

        if (IsOnSolid) return Handler.Move.MaxGroundAcceleration;

        if (IsJumping || IsFalling || IsInGas)
            return Handler.Move.MaxAirAcceleration;

        throw new InvalidOperationException(
            $"Cannot resolve max acceleration while traversal medium is {CurrentState.Medium}. NavMotor requires a known traversal medium before movement forces are evaluated.");
    }
}
