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
        Vector3d result = _preparedControl && frameRequest.Rate != TrekRate.Stationary
            ? GetHorizontalVelocity(frameRequest)
            : Vector3d.Zero;
        if (IsInLiquid)
            return ResolveLiquidVelocity(frameRequest, result);

        return ApplyGroundVelocityConstraints(WithGroundTransfer(result));
    }

    /// <summary>
    /// Computes the desired world-space velocity while controlled flight is active.
    /// </summary>
    private Vector3d GetFlightVelocity(in TrekRequest frameRequest)
    {
        // Neutral input brakes in every orientation. Skip the two basis transforms.
        if (frameRequest.Rate == TrekRate.Stationary || frameRequest.Direction == Vector3d.Zero)
            return Vector3d.Zero;

        FlyLocomotion flyModule = FlyModule!;
        Fixed64 speedMultiplier = GetVolumeSpeedMultiplier(frameRequest.Rate);
        if (speedMultiplier <= Fixed64.Zero)
            return Vector3d.Zero;

        if (!frameRequest.TryGetRotation(out var rotation))
            return LocalFlightVelocity(frameRequest.Direction, flyModule, speedMultiplier);

        var basis = rotation.ToMatrix3x3();
        var local = Fixed3x3.InverseTransformDirection(basis, frameRequest.Direction);
        return Fixed3x3.TransformDirection(basis, LocalFlightVelocity(local, flyModule, speedMultiplier));
    }

    private static Vector3d LocalFlightVelocity(Vector3d desiredLocalDirection, FlyLocomotion flyModule, Fixed64 speedMultiplier)
    {
        Vector3d desiredLocalVelocity = Vector3d.Zero;

        Vector3d horizontalInput = new(desiredLocalDirection.X, Fixed64.Zero, desiredLocalDirection.Z);
        Fixed64 horizontalMagnitude = FixedMath.Clamp01(horizontalInput.Magnitude);
        if (horizontalMagnitude > Fixed64.Zero)
            desiredLocalVelocity += horizontalInput.Normalized * (flyModule.MaxFlySpeed * speedMultiplier * horizontalMagnitude);

        if (desiredLocalDirection.Y != Fixed64.Zero)
            desiredLocalVelocity.Y = FlightControl.VerticalSpeed(desiredLocalDirection.Y,
                flyModule.MaxAscendSpeed, flyModule.MaxDescendSpeed) * speedMultiplier;

        return desiredLocalVelocity;
    }

    private Vector3d GetSlidingVelocity(in TrekRequest request, SlideLocomotion slide)
    {
        Vector3d normal = CurrentState.SurfaceNormal;
        Vector3d downhill = new Vector3d(normal.X, Fixed64.Zero, normal.Z).Normalized;
        Vector3d across = new(-downhill.Z, Fixed64.Zero, downhill.X);
        Vector3d tangent = Vector3d.Cross(normal, across).Normalized;

        // Read intent on XZ. Only the support tangent may contribute vertical motion.
        Vector3d input = Handler.Move.IsEnabled && request.Rate != TrekRate.Stationary
            ? request.Direction
            : Vector3d.Zero;
        Fixed64 alignment = FixedMath.Clamp(Vector3d.Dot(input, downhill), -Fixed64.One, Fixed64.One);
        Fixed64 speed = FixedMath.Max(Fixed64.Zero, slide.SlidingSpeed);
        Fixed64 friction = FixedMath.Max(Fixed64.Zero, CurrentState.GroundState!.Value.SurfaceFriction);
        try
        {
            Fixed64 along = SlideSpeed.Downhill(speed, FixedMath.Clamp01(slide.SpeedControl), alignment, friction);
            Fixed64 lateral = SlideSpeed.Scale(speed, Vector3d.Dot(input, across) * slide.SidewaysControl, friction);
            return tangent * along + across * lateral;
        }
        catch (OverflowException)
        {
            // No displacement was published. Release the pending traversal without rolling back module state.
            ClearTraversalFrame();
            throw;
        }
    }

    private Vector3d GetHorizontalVelocity(in TrekRequest frameRequest)
    {
        // As in flight, neutral input needs no orientation transform. Liquid forces still apply.
        if (frameRequest.Direction == Vector3d.Zero)
            return Vector3d.Zero;

        // An unrotated swimmer or walker already supplies input in the speed ellipse's axes.
        if (!frameRequest.TryGetRotation(out var rotation))
            return LocalVelocity(frameRequest.Direction, frameRequest.Rate);

        var basis = rotation.ToMatrix3x3();
        var local = Fixed3x3.InverseTransformDirection(basis, frameRequest.Direction);
        return Fixed3x3.TransformDirection(basis, LocalVelocity(local, frameRequest.Rate));
    }

    private Vector3d LocalVelocity(Vector3d direction, TrekRate rate)
    {
        Fixed64 speed = HorizontalSpeed(ref direction, rate, flying: false) * Handler.Move.MoveSpeedMultiplier;
        if (Handler.Move.ModifySpeedOnSlope && IsOnSlope(FrameSlopeAngle))
            speed *= Handler.Move.SlopeSpeedMultiplier.Evaluate(FrameSlopeAngle);
        return direction * speed;
    }

    /// <summary>
    /// Calculates the maximum allowable speed in a given movement direction.
    /// </summary>
    /// <remarks>
    /// Disabling Move suppresses walking and air steering. Flight and swimming have their own controls.
    /// With strafing disabled, the motor discards local X and evaluates the remaining forward or backward input.
    /// </remarks>
    /// <param name="desiredMovementDirection">The actor-local movement direction to evaluate.</param>
    /// <param name="rate">The rate that dictates the maximum speed allowed.</param>
    /// <returns>The maximum speed possible in the specified direction.</returns>
    public Fixed64 MaxHoritzontalSpeedInDirection(Vector3d desiredMovementDirection, TrekRate rate) =>
        HorizontalSpeed(ref desiredMovementDirection, rate, IsFlying);

    private Fixed64 HorizontalSpeed(ref Vector3d direction, TrekRate rate, bool flying)
    {
        if (direction == Vector3d.Zero)
            return Fixed64.Zero;

        if (flying)
            return GetFlightHorizontalSpeed(direction, rate);

        if (IsInLiquid)
            return WaterModule is { IsEnabled: true, CanSwim: true, IsSwimming: true } water
                ? GetEllipticalHorizontalSpeed(ref direction, water.MaxSwimSpeed, water.MaxSwimSidewaysSpeed,
                    GetVolumeSpeedMultiplier(rate))
                : Fixed64.Zero;

        return Handler.Move.IsEnabled
            ? GetEllipticalHorizontalSpeed(ref direction, GetGroundDirectionalMaxSpeed(direction, rate),
                Handler.Move.MaxSidewaysSpeed, GetAirborneControlMultiplier())
            : Fixed64.Zero;
    }

    private Fixed64 GetFlightHorizontalSpeed(Vector3d desiredMovementDirection, TrekRate rate)
    {
        FlyLocomotion flyModule = FlyModule!;
        if (!flyModule.IsEnabled || !flyModule.CanFly)
            return Fixed64.Zero;

        Fixed64 horizontalMagnitude = FixedMath.Clamp01(new Vector3d(
            desiredMovementDirection.X,
            Fixed64.Zero,
            desiredMovementDirection.Z).Magnitude);
        return horizontalMagnitude * flyModule.MaxFlySpeed * GetVolumeSpeedMultiplier(rate);
    }

    private Fixed64 GetVolumeSpeedMultiplier(TrekRate rate) =>
        rate == TrekRate.Fast ? Fixed64.One : GetReducedVolumeMultiplier(rate);

    private Fixed64 GetReducedVolumeMultiplier(TrekRate rate)
    {
        if (rate == TrekRate.Stationary)
            return Fixed64.Zero;

        var move = Handler.Move;
        if (move.MaxFastSpeed <= Fixed64.Zero)
            return Fixed64.One;

        var speed = TrekSpeed.Select(rate, move.MaxSlowSpeed, move.MaxModerateSpeed, move.MaxFastSpeed);
        return FixedMath.Clamp01(speed / move.MaxFastSpeed);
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

    private static Fixed64 GetEllipticalHorizontalSpeed(
        ref Vector3d desiredMovementDirection,
        Fixed64 longitudinalSpeed,
        Fixed64 sidewaysSpeed,
        Fixed64 controlMultiplier)
    {
        // A collapsed ellipse is a line. Keep the original stick deflection along it.
        if (sidewaysSpeed <= Fixed64.Zero)
        {
            desiredMovementDirection.X = Fixed64.Zero;
            return desiredMovementDirection.Z == Fixed64.Zero
                ? Fixed64.Zero
                : longitudinalSpeed * controlMultiplier;
        }

        Fixed64 zAxisEllipseMultiplier = longitudinalSpeed / sidewaysSpeed;
        if (zAxisEllipseMultiplier <= Fixed64.Zero)
            return Fixed64.Zero;

        // For a circular speed limit FixedMathSharp leaves unit input unchanged
        // and reports exactly one for its magnitude. Test the horizontal plane only.
        if (zAxisEllipseMultiplier == Fixed64.One &&
            new Vector3d(desiredMovementDirection.X, default, desiredMovementDirection.Z).IsNormalized())
            return sidewaysSpeed * controlMultiplier;

        Fixed64 scaledZ = desiredMovementDirection.Z / zAxisEllipseMultiplier;
        // A tiny width can saturate the ratio or erase a partial stick input.
        if (zAxisEllipseMultiplier == Fixed64.MaxValue ||
            (scaledZ == Fixed64.Zero && desiredMovementDirection.Z != Fixed64.Zero))
            return EllipseRadius(desiredMovementDirection, longitudinalSpeed, sidewaysSpeed) * controlMultiplier;

        Vector3d normalized = new Vector3d(desiredMovementDirection.X, Fixed64.Zero, scaledZ).Normalized;
        Fixed64 length = new Vector3d(
            normalized.X,
            Fixed64.Zero,
            normalized.Z * zAxisEllipseMultiplier).Magnitude;
        return length * sidewaysSpeed * controlMultiplier;
    }

    private static Fixed64 EllipseRadius(Vector3d direction, Fixed64 longitudinal, Fixed64 sideways)
    {
        // Intersect the horizontal ray with the ellipse without dividing its axes.
        // Vertical-only input has no horizontal radius.
        var unit = new Vector2d(direction.X, direction.Z).Normalized;
        var denominator = new Vector2d(unit.X * longitudinal, unit.Y * sideways).Magnitude;
        return Fixed64.TryMultiplyDivide(longitudinal, sideways, denominator, out var radius)
            ? radius
            : Fixed64.Zero;
    }

    private Fixed64 GetGroundDirectionalMaxSpeed(Vector3d desiredMovementDirection, TrekRate rate)
    {
        if (desiredMovementDirection.Z < Fixed64.Zero)
            return rate is >= TrekRate.Slow and <= TrekRate.Fast ? Handler.Move.MaxBackwardsSpeed : Fixed64.Zero;

        var move = Handler.Move;
        return TrekSpeed.Select(rate, move.MaxSlowSpeed, move.MaxModerateSpeed, move.MaxFastSpeed);
    }

    private Vector3d ResolveLiquidVelocity(in TrekRequest frameRequest, Vector3d desiredVelocity)
    {
        // UpdateSwimState already applied permission and input for this traversal.
        if (WaterModule is not { IsEnabled: true, IsSwimming: true } water)
            return Vector3d.Zero;

        if (frameRequest.Direction.Y != Fixed64.Zero)
            desiredVelocity.Y = frameRequest.Direction.Y * water.MaxSwimSpeed * GetVolumeSpeedMultiplier(frameRequest.Rate);

        if (desiredVelocity != Vector3d.Zero)
            desiredVelocity *= WaterControl.RetainedSpeed(Handler.Move.WaterDragFactor);

        return desiredVelocity;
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
