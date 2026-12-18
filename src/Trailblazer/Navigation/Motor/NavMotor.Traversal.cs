//=======================================================================
// NavMotor.Traversal.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Runtime.CompilerServices;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <content>Prepares traversal state and resolves the frame's locomotion and platform motion.</content>
public partial class NavMotor
{
    #region Request Traversal

    /// <summary>
    /// Resolves one fixed frame's locomotion and platform motion into displacement and rotation outputs.
    /// </summary>
    /// <remarks>
    /// This method opens a traversal phase for the current frame so duplicate motion accumulation is rejected
    /// until the host calls <see cref="FinalizeTraversal"/> or <see cref="AbortTraversalFrame"/>.
    /// <see cref="HasPendingFlight"/> describes the proposal. <see cref="IsFlying"/> changes at flight commitment.
    /// A proposed jump affects the requested displacement only. Finalization spends an accepted launch
    /// and notifies observers after the host resolves the frame.
    /// The locomotion displacement includes the fixed timestep and any inherited airborne drift.
    /// Apply the separate attachment displacement once, including on the proposed jump step.
    /// Neither displacement output is a physical force or impulse; do not apply another timestep or inverse-mass conversion.
    /// </remarks>
    /// <param name="request">The movement intent and transform snapshots for this fixed frame.</param>
    /// <param name="locomotionDisplacement">The world-space locomotion displacement, in world units, for this fixed frame.</param>
    /// <param name="platformDisplacement">The additional world-space platform displacement, in world units.</param>
    /// <param name="platformRotationDelta">The platform rotation delta to apply to the object.</param>
    /// <exception cref="OverflowException">An unrepresentable slide or uncapped fall speed aborts the pending traversal.</exception>
    public bool TryTraversal(
        TrekRequest request,
        out Vector3d locomotionDisplacement,
        out Vector3d platformDisplacement,
        out FixedQuaternion platformRotationDelta)
        => TryTraversal(request, null, out locomotionDisplacement, out platformDisplacement, out platformRotationDelta);

    internal bool TryTraversal(
        TrekRequest request,
        Vector3d? approachTarget,
        out Vector3d locomotionDisplacement,
        out Vector3d platformDisplacement,
        out FixedQuaternion platformRotationDelta)
    {
        ResetTraversalOutputs(out locomotionDisplacement, out platformDisplacement, out platformRotationDelta);
        if (!TryBeginTraversalFrame())
            return false;

        _executingTraversal = true;
        try
        {
            PrepareTraversalState(request);
            Vector3d approachCorrection = ResolveTraversalForces(request, approachTarget);

            locomotionDisplacement = ResolveLocomotionDisplacement();
            _requestedVerticalTravel = locomotionDisplacement.Y;
            locomotionDisplacement += approachCorrection;
            var platform = PlatformModule;
            var anchor = platform.SampleVelocity();
            if (platform.HasMotion)
            {
                ResolvePlatformTraversal(request, anchor, ref platformDisplacement, ref platformRotationDelta);
                if (_drift != Vector3d.Zero)
                    locomotionDisplacement += _drift * DeltaTime;
                _carry = platformDisplacement;
                _requestedTravel = locomotionDisplacement + platformDisplacement;
            }
            return true;
        }
        finally
        {
            _executingTraversal = false;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ResetTraversalOutputs(
        out Vector3d locomotionDisplacement,
        out Vector3d platformDisplacement,
        out FixedQuaternion platformRotationDelta)
    {
        locomotionDisplacement = Vector3d.Zero;
        platformDisplacement = Vector3d.Zero;
        platformRotationDelta = FixedQuaternion.Identity;
    }

    private Vector3d _drift;
    private Vector3d _requestedTravel;
    private Vector3d _carry;
    private Fixed64 _requestedVerticalTravel;
    private bool _applyingFall;
    private bool _preparedControl;

    /// <summary>Gets whether the open traversal uses flight steering, including continued flight.</summary>
    /// <remarks>Use this during host resolution and <see cref="IsFlying"/> after finalization.</remarks>
    public bool HasPendingFlight { get; private set; }

    private bool TryBeginTraversalFrame()
    {
        if (!IsInitialized)
            return false;

        if (TraversalInProgress)
        {
            ChronicleGuard.ThrowIfTrue(
                FrameCount != _pendingTraversalFrame
                    || !ReferenceEquals(_pendingTraversalLifetime, RequireContext().ClockLifetime),
                message: $"NavMotor traversal from frame {_pendingTraversalFrame} was never finalized or aborted before frame {FrameCount}. Call FinalizeTraversal(...) or AbortTraversalFrame() in the same frame that opened traversal.");

            return false;
        }

        TraversalInProgress = true;
        _pendingTraversalFrame = FrameCount;
        _pendingTraversalLifetime = RequireContext().ClockLifetime;
        return true;
    }

    private void PrepareTraversalState(in TrekRequest request)
    {
        TrailblazerLogger.DebugChannel.Info(
            $"NavMotor State: Grounded={IsOnSolid}, InAir={IsInGas}, InWater={IsInLiquid}, Flying={IsFlying}, InLimbo={InLimbo}, Velocity={Handler.Move.FrameVelocity}");

        // Calculate the slope angle for the current frame based on the movement direction and surface normal.
        FrameSlopeAngle = CurrentState.GetSignedSlopeAngle(request.Direction);

        // Store the current velocity for manipulation.
        _forceOutput = Handler.Move.FrameVelocity;
        _applyingFall = false;

        // If a grip is lost, an uncapped fall may start this frame. Validate it before
        // releasing the grip or publishing control, platform or descent changes.
        var release = UpdateClimbState(request);
        var control = ResolveAirControl(request, IsClimbing && !release.HasValue);
        if (release.HasValue)
        {
            StopClimb(release.GetValueOrDefault());
            // The host can revoke flight during the release callback.
            control = ResolveAirControl(request, IsClimbing);
        }

        if (JumpModule is { IsCoolingDown: true } jump)
            _nextCooldown = JumpTiming.AdvanceCooldown(jump.CooldownTimer, DeltaTime, jump.CooldownTime);

        HasPendingFlight = control.Flying;
        UpdateSwimState(request);
        if (!HasPendingFlight)
            Handler.Fall.IsControlledDescending = control.Braking;
    }

    #region Traversal Force Resolution

    private Vector3d ResolveTraversalForces(in TrekRequest request, Vector3d? approachTarget)
    {
        // Flight owns all three axes. Leave the previous fall, hold and slope state
        // intact until the host accepts the frame, even when steering to a hover.
        if (HasPendingFlight)
        {
            _preparedControl = true;
            // As in side-view, a floor correction is not takeoff speed.
            if (IsOnSolid)
                _forceOutput.Y = Fixed64.Zero;
            ApplyDesiredVelocity(GetFlightVelocity(request));
            var correction = ResolveApproachCorrection(request, approachTarget);
            _forceOutput.Y -= FlightControl.ResidualGravity(Handler.Forces.Gravity * DeltaTime, FlyModule!.GravityCompensation);
            return correction;
        }

        ComputeMovementForces(request);
        Vector3d approachCorrection = ResolveApproachCorrection(request, approachTarget);

        // Only held input extends a previous launch. A press independently requests a new impulse.
        _releaseHold = JumpModule is { IsHoldingJump: true } held
            && (!request.IsHoldingJump || !JumpTiming.CanExtend(ElapsedTime, held.JumpStartTime, held.HoldDuration));
        ApplyEnvironmentalForces();
        if (request.IsRequestingJump && request.CanAffordJump && CanApplyJumpForce(request.Origin.Y))
            PrepareLaunch(approachCorrection);
        return approachCorrection;
    }

    private Vector3d ResolveApproachCorrection(in TrekRequest request, Vector3d? approachTarget)
    {
        if (!approachTarget.HasValue || !_preparedControl)
            return Vector3d.Zero;

        Vector3d remaining = approachTarget.Value - (request.FootPosition ?? request.Origin);
        Vector3d movement = ResolveLocomotionDisplacement();
        bool horizontalApproach = !HasPendingFlight && !IsClimbing && WaterModule?.IsSwimming != true;
        if (horizontalApproach)
        {
            remaining.Y = Fixed64.Zero;
            movement.Y = Fixed64.Zero;
        }

        // Bound controlled approach motion at an exact waypoint. Keep
        // the correction in displacement units: velocity round-tripping loses
        // low bits. Gravity, jumping and platform carry are applied independently.
        if (remaining == Vector3d.Zero
            || Vector3d.CompareProjection(movement, remaining, remaining) < 0)
        {
            return Vector3d.Zero;
        }

        Vector3d correction = remaining - movement;
        Vector3d normal = CurrentState.SurfaceNormal;
        if (horizontalApproach && IsOnSolid && normal.Y > Fixed64.Zero)
        {
            // Lift the horizontal correction along the sampled support plane,
            // not toward target Y. Divide first to preserve tiny slope steps.
            Vector3d slope = new(normal.X / normal.Y, Fixed64.Zero, normal.Z / normal.Y);
            correction.Y = -Vector3d.Dot(slope, correction);
        }

        return correction;
    }

    /// <summary>
    /// Computes the movement forces based on the traversal state and applies them to the object.
    /// </summary>
    /// <remarks>
    /// This method determines whether the object is in control, calculates velocity adjustments,
    /// and applies constraints such as slope resistance and airborne drag.
    /// </remarks>
    private void ComputeMovementForces(in TrekRequest frameRequest)
    {
        bool steep = HasUncontrolledSlope;
        UpdateSlideState(steep);
        bool inLimbo = InLimboWithoutFlight;
        _preparedControl = !steep && !inLimbo;
        if (inLimbo)
            return;

        ResetDownwardMomentumIfNeeded();

        if (SlideModule is { IsSliding: true } slide)
        {
            ApplyDesiredVelocity(WithGroundTransfer(GetSlidingVelocity(frameRequest, slide)));
            return;
        }

        Vector3d desiredVelocity = GetDesiredVelocity(frameRequest);

        if (TryApplyStationaryGroundFriction(frameRequest.Direction))
            return;

        ApplyDesiredVelocity(desiredVelocity);
    }

    // FrameSlopeAngle still describes the previous contact at commit.
    private bool HasUncontrolledSlope => IsTooSteep(CurrentState.SlopeAngle) && !IsClimbing && !IsFlying;

    private void UpdateSlideState(bool steep)
    {
        if (SlideModule is { } slide)
            slide.IsSliding = steep && slide.IsEnabled && CurrentState.SurfaceNormal.Y > Fixed64.Zero;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ResetDownwardMomentumIfNeeded()
    {
        if (IsClimbing)
        {
            _forceOutput = Vector3d.Zero;
            return;
        }

        // Swim steering and buoyancy integrate from accepted speed on all three axes.
        if ((!IsOnSolid || WasInGas) && !(IsInLiquid && WaterModule?.IsEnabled == true))
            _forceOutput.Y = Fixed64.Zero;
    }

    /// <summary>
    /// Determines the desired velocity based on input direction, movement constraints, and traversal state.
    /// </summary>
    /// <returns>The computed velocity vector that the object should move toward.</returns>
    private Vector3d GetDesiredVelocity(in TrekRequest frameRequest)
    {
        if (ClimbModule?.IsMantling == true)
            return GetMantleVelocity(frameRequest.Origin);

        if (IsClimbing)
            return GetClimbVelocity(frameRequest);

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
        Fixed64 speedMultiplier = GetFlightSpeedMultiplier(frameRequest.Rate);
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

    private Vector3d GetClimbVelocity(in TrekRequest frameRequest)
    {
        if (frameRequest.Rate == TrekRate.Stationary)
            return Vector3d.Zero;

        ClimbLocomotion climbModule = ClimbModule!;
        Vector3d upAxis = climbModule.AttachedUpDirection != Vector3d.Zero
            ? climbModule.AttachedUpDirection.Normalized
            : Vector3d.Up;
        Vector3d outwardNormal = climbModule.AttachedSurfaceNormal != Vector3d.Zero
            ? climbModule.AttachedSurfaceNormal.Normalized
            : Vector3d.Backward;
        Vector3d lateralAxis = Vector3d.Cross(upAxis, outwardNormal);
        if (lateralAxis == Vector3d.Zero)
            lateralAxis = Vector3d.Cross(Vector3d.Up, outwardNormal);
        if (lateralAxis == Vector3d.Zero)
            lateralAxis = Vector3d.Right;
        lateralAxis = lateralAxis.Normalized;

        Fixed64 verticalAmount = ClimbControl.AlongAxis(Vector3d.Dot(frameRequest.Direction, upAxis),
            climbModule.ActiveAllowDescent);

        Fixed64 lateralAmount = climbModule.ActiveAllowLateralTraverse
            ? Vector3d.Dot(frameRequest.Direction, lateralAxis)
            : Fixed64.Zero;

        Vector3d climbDirection = (upAxis * verticalAmount) + (lateralAxis * lateralAmount);
        Fixed64 inputMagnitude = FixedMath.Clamp01(climbDirection.Magnitude);
        if (inputMagnitude <= Fixed64.Zero)
            return Vector3d.Zero;

        return climbDirection.Normalized * (climbModule.MaxClimbSpeed * inputMagnitude);
    }

    private Vector3d GetMantleVelocity(Vector3d origin)
    {
        ClimbLocomotion climbModule = ClimbModule!;
        if (!climbModule.MantleTargetPosition.HasValue)
            return Vector3d.Zero;

        Vector3d mantleTargetPosition = climbModule.MantleTargetPosition.GetValueOrDefault();
        Vector3d toTarget = mantleTargetPosition - origin;
        if (toTarget == Vector3d.Zero)
            return Vector3d.Zero;

        Fixed64 distance = toTarget.Magnitude;
        if (distance <= climbModule.ClimbStartTolerance)
            return Vector3d.Zero;

        return toTarget.Normalized * climbModule.MaxClimbSpeed;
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
        Fixed64 speed = HorizontalSpeed(direction, rate, flying: false) * Handler.Move.MoveSpeedMultiplier;
        if (Handler.Move.ModifySpeedOnSlope && IsOnSlope(FrameSlopeAngle))
            speed *= Handler.Move.SlopeSpeedMultiplier.Evaluate(FrameSlopeAngle);
        return direction * speed;
    }

    /// <summary>
    /// Calculates the maximum allowable speed in a given movement direction.
    /// </summary>
    /// <remarks>Disabling Move suppresses walking and air steering. Flight and swimming have their own controls.</remarks>
    /// <param name="desiredMovementDirection">The movement direction to evaluate.</param>
    /// <param name="rate">The rate that dictates the maximum speed allowed.</param>
    /// <returns>The maximum speed possible in the specified direction.</returns>
    public Fixed64 MaxHoritzontalSpeedInDirection(Vector3d desiredMovementDirection, TrekRate rate) =>
        HorizontalSpeed(desiredMovementDirection, rate, IsFlying);

    private Fixed64 HorizontalSpeed(Vector3d desiredMovementDirection, TrekRate rate, bool flying)
    {
        if (desiredMovementDirection == Vector3d.Zero)
            return Fixed64.Zero;

        if (flying)
            return GetFlightHorizontalSpeed(desiredMovementDirection, rate);

        if (IsInLiquid)
            return GetLiquidHorizontalSpeed(desiredMovementDirection);

        return Handler.Move.IsEnabled ? GetGroundHorizontalSpeed(desiredMovementDirection, rate) : Fixed64.Zero;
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
        return horizontalMagnitude * flyModule.MaxFlySpeed * GetFlightSpeedMultiplier(rate);
    }

    private Fixed64 GetFlightSpeedMultiplier(TrekRate rate)
    {
        if (rate == TrekRate.Stationary)
            return Fixed64.Zero;

        Fixed64 maxFastSpeed = Handler.Move.MaxFastSpeed;
        if (rate == TrekRate.Fast || maxFastSpeed <= Fixed64.Zero)
            return Fixed64.One;

        return FixedMath.Clamp(GetScaledFlightSpeedMultiplier(rate, maxFastSpeed), Fixed64.Zero, Fixed64.One);
    }

    private Fixed64 GetLiquidHorizontalSpeed(Vector3d desiredMovementDirection)
    {
        if (WaterModule?.IsEnabled != true
            || !WaterModule.CanSwim
            || !WaterModule.IsSwimming)
        {
            return Fixed64.Zero;
        }

        Fixed64 ellipseMultiplier = WaterModule.MaxSwimSpeed / WaterModule.MaxSwimSidewaysSpeed;
        if (ellipseMultiplier <= Fixed64.Zero)
            return Fixed64.Zero;

        return GetEllipticalHorizontalSpeed(
            desiredMovementDirection,
            ellipseMultiplier,
            WaterModule.MaxSwimSidewaysSpeed,
            Fixed64.One);
    }

    private Fixed64 GetGroundHorizontalSpeed(Vector3d desiredMovementDirection, TrekRate rate)
    {
        Fixed64 maxSpeed = GetGroundDirectionalMaxSpeed(desiredMovementDirection, rate);
        Fixed64 ellipseMultiplier = maxSpeed / Handler.Move.MaxSidewaysSpeed;
        if (ellipseMultiplier <= Fixed64.Zero)
            return Fixed64.Zero;

        return GetEllipticalHorizontalSpeed(
            desiredMovementDirection,
            ellipseMultiplier,
            Handler.Move.MaxSidewaysSpeed,
            GetAirborneControlMultiplier());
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
        Vector3d desiredMovementDirection,
        Fixed64 zAxisEllipseMultiplier,
        Fixed64 sidewaysSpeed,
        Fixed64 controlMultiplier)
    {
        // For a circular speed limit FixedMathSharp leaves unit input unchanged
        // and reports exactly one for its magnitude. Test the horizontal plane only.
        if (zAxisEllipseMultiplier == Fixed64.One &&
            new Vector3d(desiredMovementDirection.X, default, desiredMovementDirection.Z).IsNormalized())
            return sidewaysSpeed * controlMultiplier;

        Vector3d normalized = new Vector3d(
            desiredMovementDirection.X,
            Fixed64.Zero,
            desiredMovementDirection.Z / zAxisEllipseMultiplier).Normalized;
        Fixed64 length = new Vector3d(
            normalized.X,
            Fixed64.Zero,
            normalized.Z * zAxisEllipseMultiplier).Magnitude;
        return length * sidewaysSpeed * controlMultiplier;
    }

    private Fixed64 GetGroundDirectionalMaxSpeed(Vector3d desiredMovementDirection, TrekRate rate)
    {
        if (desiredMovementDirection.Z < Fixed64.Zero)
            return Handler.Move.MaxBackwardsSpeed;

        return rate switch
        {
            TrekRate.Slow => Handler.Move.MaxSlowSpeed,
            TrekRate.Moderate => Handler.Move.MaxModerateSpeed,
            TrekRate.Fast => Handler.Move.MaxFastSpeed,
            _ => Fixed64.Zero
        };
    }

    private Vector3d ResolveLiquidVelocity(in TrekRequest frameRequest, Vector3d desiredVelocity)
    {
        // UpdateSwimState already applied permission and input for this traversal.
        if (WaterModule is not { IsEnabled: true, IsSwimming: true } water)
            return Vector3d.Zero;

        if (frameRequest.Direction.Y != Fixed64.Zero)
            desiredVelocity.Y = frameRequest.Direction.Y * water.MaxSwimSpeed;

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

        Fixed64 maxVelocityChange = GetMaxAcceleration(HasPendingFlight) * DeltaTime;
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
    public Fixed64 GetMaxAcceleration() => GetMaxAcceleration(IsFlying);

    private Fixed64 GetMaxAcceleration(bool flying)
    {
        ChronicleGuard.ThrowIfTrue(
            CurrentState == null,
            message: "NavMotor must be initialized before querying max acceleration.");

        if (IsInLiquid)
            // Water brakes entry momentum even when the swimmer has no steering input.
            return WaterModule?.IsEnabled == true
                ? WaterModule.MaxSwimAcceleration
                : Handler.Move.MaxAirAcceleration;

        if (IsClimbing)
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

    private void ApplyEnvironmentalForces()
    {
        Fixed64 gravityStep = Handler.Forces.Gravity * DeltaTime;

        if (IsClimbing)
        {
            Fixed64 gravityCompensation = FixedMath.Clamp(
                ClimbModule!.GravityCompensationWhileClimbing,
                Fixed64.Zero,
                Fixed64.One);
            _forceOutput.Y -= gravityStep * (Fixed64.One - gravityCompensation);
            return;
        }

        if (IsOnSolid)
        {
            // Slide already targets the tangent. A ground-stick impulse would drive it into the ramp.
            if (SlideModule?.IsSliding == true)
                return;

            if (CurrentState.SurfaceNormal == Vector3d.Zero
                || CurrentState.SlopeAngle == Fixed64.Zero)
            {
                _forceOutput.Y = FixedMath.Min(Fixed64.Zero, _forceOutput.Y);
            }
            _forceOutput.Y -= gravityStep;
            return;
        }

        if (IsInLiquid)
        {
            // Apply buoyancy if we can swim, otherwise apply gravity as normal.
            // Even if we can swim, we still apply gravity but reduce it based on the buoyancy factor to
            // create a more natural sinking effect when not actively swimming upwards.
            if (WaterModule?.IsEnabled == true)
                _forceOutput.Y += WaterControl.BuoyancyStep(gravityStep, WaterModule.BuoyancyFactor);
            else
                _forceOutput.Y = Handler.Move.FrameVelocity.Y - gravityStep;

            return;
        }

        if (!IsInGas) return;

        _applyingFall = true;
        if (Handler.Fall.IsControlledDescending)
        {
            ApplyControlledDescentForces(gravityStep);
            return;
        }

        _forceOutput.Y = Handler.Move.FrameVelocity.Y - gravityStep;

        // When jumping up we don't apply gravity for some time when the user is holding the jump button.
        // This allows for more control over jump height by pressing the button longer.
        JumpLocomotion? jumpModule = JumpModule;
        if (!_releaseHold && IsJumping && jumpModule!.IsHoldingJump)
            _forceOutput += jumpModule.FrameJumpDirection * gravityStep;

        // Limiting the gravity step before hold compensation would add energy to a held jump.
        _forceOutput.Y = FallSpeed.Clamp(_forceOutput.Y, Handler.Forces.Limit);
    }

    private void ApplyControlledDescentForces(Fixed64 gravityStep)
    {
        FallLocomotion fall = Handler.Fall;
        _forceOutput.Y = ControlledDescent.Step(Handler.Move.FrameVelocity.Y, fall.ControlledDescentTerminalSpeed,
            fall.ControlledDescentDeceleration, DeltaTime, gravityStep);
    }

    private bool CanApplyJumpForce(Fixed64 rootHeight)
    {
        if (JumpModule?.IsEnabled != true || !_preparedControl)
            return false;

        if (IsFalling)
            return false;

        if (IsInGas && !IsClimbing && !Handler.Jumps.IsAscent(Handler.Move.FrameVelocity.Y))
            return false;

        if (IsClimbing && !ClimbModule!.ActiveAllowDetachJump)
            return false;

        if (IsInLiquid && (WaterModule is not { IsEnabled: true, CanBreachWater: true }
            || rootHeight < CurrentState.SurfaceLevel))
            return false;

        return JumpModule.HasRemainingLaunch && !_nextCooldown.HasValue;
    }

    private (bool Flying, bool Braking) ResolveAirControl(in TrekRequest request, bool climbing)
    {
        bool flying = CanFly(request) && !climbing;
        bool braking = CanControlDescent(request) && IsInGas && !flying && !climbing;
        if (_forceOutput.Y < Fixed64.Zero && IsInGas && !Handler.Forces.Limit.HasValue)
            ValidateUncappedFall(climbing, flying, braking);
        return (flying, braking);
    }

    private void ValidateUncappedFall(bool climbing, bool flying, bool braking)
    {
        if ((climbing | flying | braking) || Fixed64.TrySubtract(_forceOutput.Y, Handler.Forces.Gravity * DeltaTime, out _))
            return;

        ClearTraversalFrame();
        throw new OverflowException("Uncapped fall speed exceeds the representable range.");
    }

    // Null leaves the grip intact. A release distinguishes an intentional stop from a forced slip.
    private bool? UpdateClimbState(in TrekRequest request)
    {
        if (ClimbModule?.IsEnabled != true || ClimbModule.IsMantling)
            return null;

        bool canAttemptClimb = request.IsRequestingClimb
            && ClimbModule.CanClimb
            && !IsInLiquid
            && CurrentState.Medium != TraversalMedium.Unknown;
        if (!canAttemptClimb)
            return ClimbModule.IsClimbing ? false : null;

        if (ClimbModule.ClimbResolver == null
            || !ClimbModule.ClimbResolver.TryResolveClimbAffordance(request, CurrentState, out ClimbAffordanceSnapshot snapshot))
            return ClimbModule.IsClimbing ? true : null;

        if (ClimbModule.IsClimbing)
        {
            bool canContinue = snapshot.CanContinueClimb
                && IsCompatibleClimbAffordance(snapshot);
            if (!canContinue)
                return true;

            ClimbModule.ApplyClimbSnapshot(snapshot);

            if (ShouldStartMantle(request, snapshot))
                StartMantle(snapshot);
        }
        else if (snapshot.CanStartClimb)
            StartClimb(snapshot);

        return null;
    }

    private bool IsCompatibleClimbAffordance(ClimbAffordanceSnapshot snapshot)
    {
        ClimbLocomotion climbModule = ClimbModule!;

        if (climbModule.AttachmentId.HasValue && snapshot.AffordanceId.HasValue)
            return climbModule.AttachmentId.Value == snapshot.AffordanceId.Value;

        if (snapshot.Kind != climbModule.ActiveClimbKind)
            return false;

        if (!HasCompatibleClimbAxes(snapshot))
            return false;

        Fixed64 tolerance = GetClimbContinuityTolerance();
        return (snapshot.AttachmentPoint - climbModule.AttachmentPoint).MagnitudeSquared <= tolerance * tolerance;
    }

    private bool HasCompatibleClimbAxes(ClimbAffordanceSnapshot snapshot)
    {
        ClimbLocomotion climbModule = ClimbModule!;

        if (climbModule.AttachedSurfaceNormal != Vector3d.Zero
            && snapshot.SurfaceNormal != Vector3d.Zero
            && Vector3d.Dot(climbModule.AttachedSurfaceNormal.Normalized, snapshot.SurfaceNormal.Normalized) <= Fixed64.Zero)
        {
            return false;
        }

        if (climbModule.AttachedUpDirection != Vector3d.Zero
            && snapshot.UpDirection != Vector3d.Zero
            && Vector3d.Dot(climbModule.AttachedUpDirection.Normalized, snapshot.UpDirection.Normalized) <= Fixed64.Zero)
        {
            return false;
        }

        return true;
    }

    private Fixed64 GetClimbContinuityTolerance()
    {
        ClimbLocomotion climbModule = ClimbModule!;

        Fixed64 frameTravelAllowance = climbModule.MaxClimbSpeed * DeltaTime;
        return climbModule.ClimbStartTolerance + frameTravelAllowance;
    }

    private void StartClimb(ClimbAffordanceSnapshot snapshot)
    {
        ClimbLocomotion climbModule = ClimbModule!;

        climbModule.ApplyClimbSnapshot(snapshot);
        Handler.Jumps.Reset();
        climbModule.IsClimbing = true;
        climbModule.IsMantling = false;

        if (IsFalling)
            Handler.ClearTransientState<FallLocomotion>();

        if (JumpModule != null)
        {
            JumpModule.IsJumping = false;
            JumpModule.IsHoldingJump = false;
        }

        // Grip acquisition is immediate. Its callback must never see two active modes.
        if (FlyModule != null)
            FlyModule.IsFlying = false;

        if (SlideModule != null)
            SlideModule.IsSliding = false;

        Events.OnStartClimb?.Invoke(snapshot);
    }

    private bool ShouldStartMantle(in TrekRequest request, ClimbAffordanceSnapshot snapshot)
    {
        ClimbLocomotion climbModule = ClimbModule!;
        if (!ClimbControl.CanMantle(snapshot.Kind, climbModule.ActiveAllowMantle) || request.Rate == TrekRate.Stationary)
            return false;

        Vector3d upAxis = climbModule.AttachedUpDirection != Vector3d.Zero
            ? climbModule.AttachedUpDirection.Normalized
            : Vector3d.Up;
        return Vector3d.Dot(request.Direction, upAxis) > Fixed64.Zero;
    }

    private void StartMantle(ClimbAffordanceSnapshot snapshot)
    {
        ClimbLocomotion climbModule = ClimbModule!;

        climbModule.ApplyClimbSnapshot(snapshot);
        climbModule.IsMantling = true;
        Events.OnStartMantle?.Invoke();
    }

    private bool CanFly(in TrekRequest request) =>
        request.IsRequestingFlight && FlyModule is { IsEnabled: true, CanFly: true }
            && !IsInLiquid && CurrentState.Medium != TraversalMedium.Unknown;

    private bool? _previousSwim;

    private void UpdateSwimState(in TrekRequest request)
    {
        WaterLocomotion? waterModule = WaterModule;
        if (waterModule?.IsEnabled != true)
            return;

        // Facing needs the admitted swim mode during preparation. Restore it on abort.
        _previousSwim = waterModule.IsSwimming;
        waterModule.RequestedSwimThisTraversal = request.IsRequestingSwim;
        waterModule.IsSwimming = IsInLiquid
            && waterModule.CanSwim
            && request.IsRequestingSwim;
    }

    private bool CanControlDescent(in TrekRequest request)
    {
        FallLocomotion fall = Handler.Fall;
        // A blocked fall can remain airborne at rest. Require motion before braking again.
        return request.IsRequestingControlledDescent && fall.IsEnabled && fall.CanControlDescent
            && IsFalling && Handler.Move.FrameVelocity.Y != Fixed64.Zero
            && fall.ControlledDescentTerminalSpeed > Fixed64.Zero
            && fall.ControlledDescentDeceleration > Fixed64.Zero;
    }

    #endregion

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Vector3d ResolveLocomotionDisplacement()
    {
        return _forceOutput != Vector3d.Zero
            ? _forceOutput * DeltaTime
            : Vector3d.Zero;
    }

    private void ResolvePlatformTraversal(
        in TrekRequest request, Vector3d anchor,
        ref Vector3d platformDisplacement,
        ref FixedQuaternion platformRotationDelta)
    {
        PlatformLocomotion platformModule = PlatformModule;

        if (HasPendingFlight || IsClimbing)
            return;

        if (!platformModule.IsActive)
        {
            if (IsInGas)
                _drift = platformModule.FramePlatformVelocity;
            return;
        }

        // The rider is still attached at the start of a launch. A ceiling may keep it there.
        if (!(IsOnSolid || platformModule.IsLockedToPlatform)
            || IsJumping || platformModule.AwaitingFirstPose)
            return;

        platformModule.ResolveInfluence(
            request.FootPosition ?? request.Origin,
            request.Rotation, anchor,
            out platformDisplacement,
            out platformRotationDelta);
    }

    #endregion
}
