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
    /// until the host calls <see cref="LateSimulate"/> or <see cref="AbortTraversalFrame"/>.
    /// <see cref="HasPendingFlight"/> and <see cref="HasPendingClimb"/> describe proposed control.
    /// Read <see cref="IsFlying"/> and <see cref="IsClimbing"/> after finalization for the accepted modes.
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
    /// <param name="approachTarget">
    /// Optional world-space endpoint for controlled travel, measured from the request's foot position
    /// or its origin when omitted. This limits distance only. Use <see cref="SpatialMovement.Simulate"/>
    /// to check the resulting step against the route.
    /// Walking follows the support plane. Gravity, jump and platform motion remain independent.
    /// </param>
    /// <exception cref="OverflowException">An unrepresentable propulsion speed, velocity change, mantle displacement or uncapped fall speed aborts the pending traversal.</exception>
    public bool Simulate(
        TrekRequest request,
        out Vector3d locomotionDisplacement,
        out Vector3d platformDisplacement,
        out FixedQuaternion platformRotationDelta,
        Vector3d? approachTarget = null)
    {
        RequireStandalone();
        return Simulate(request, approachTarget, out locomotionDisplacement, out platformDisplacement, out platformRotationDelta);
    }

    internal bool Simulate(
        TrekRequest request,
        Vector3d? approachTarget,
        out Vector3d locomotionDisplacement,
        out Vector3d platformDisplacement,
        out FixedQuaternion platformRotationDelta,
        SpatialTravel travel = default)
    {
        ResetTraversalOutputs(out locomotionDisplacement, out platformDisplacement, out platformRotationDelta);
        if (!TryBeginTraversalFrame())
            return false;

        _executingTraversal = true;
        try
        {
            PrepareTraversalState(request);
            Vector3d approachCorrection = ResolveTraversalForces(request, approachTarget, travel);

            locomotionDisplacement = ResolveLocomotionDisplacement();
            _requestedVerticalTravel = locomotionDisplacement.Y;
            locomotionDisplacement += approachCorrection;
            var platform = PlatformModule;
            var anchor = platform.SampleVelocity(request);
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
        catch (OverflowException)
        {
            // Checked propulsion can fail after swim preparation. Restore the accepted mode as on abort.
            CancelTraversal();
            throw;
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
            ChronicleGuard.ThrowIfTrue(!IsPendingTraversalCurrent(),
                message: $"NavMotor traversal from frame {_pendingTraversal.Frame} was never finalized or aborted before frame {FrameCount}. Finish the frame that opened traversal through its owning Navigator or standalone motor.");

            return false;
        }

        _pendingTraversal = NavigatorFrame.Capture(RequireContext());
        _previousControlledDescent = Handler.Fall.IsControlledDescending;
        TraversalInProgress = true;
        return true;
    }

    private bool IsPendingTraversalCurrent() =>
        _pendingTraversal.IsCurrent(RequireContext());

    private void PrepareTraversalState(in TrekRequest request)
    {
        TrailblazerLogger.DebugChannel.Info(
            $"NavMotor State: Grounded={IsGrounded}, InAir={IsInGas}, InWater={IsInLiquid}, Flying={IsFlying}, InLimbo={InLimbo}, Velocity={Handler.Move.FrameVelocity}");

        // Calculate the slope angle for the current frame based on the movement direction and surface normal.
        FrameSlopeAngle = CurrentState.GetSignedSlopeAngle(request.Direction);

        // Store the current velocity for manipulation.
        _forceOutput = Handler.Move.FrameVelocity;
        _applyingFall = false;

        // If a grip is lost, an uncapped fall may start this frame. Validate it before
        // releasing the grip or publishing control, platform or descent changes.
        if (JumpModule is { IsCoolingDown: true } jump)
            _nextCooldown = JumpTiming.AdvanceCooldown(jump.CooldownTimer, DeltaTime, jump.CooldownTime);
        PrepareClimb(request);
        var control = ResolveAirControl(request, HasPendingClimb);
        HasPendingFlight = control.Flying;
        UpdateSwimState(request);
        if (!HasPendingFlight && !HasPendingClimb)
            Handler.Fall.IsControlledDescending = control.Braking;
    }

    #region Traversal Force Resolution

    private Vector3d ResolveTraversalForces(in TrekRequest request, Vector3d? approachTarget, SpatialTravel travel)
    {
        // Flight owns all three axes. Leave the previous fall, hold and slope state
        // intact until the host accepts the frame, even when steering to a hover.
        if (HasPendingFlight)
        {
            var correction = PreparePropulsion(request, approachTarget, travel, out _);
            _forceOutput.Y -= FlightControl.ResidualGravity(Handler.Forces.Gravity * DeltaTime, FlyModule!.GravityCompensation);
            return correction;
        }

        if (HasPendingClimb)
            return ResolveClimbForces(request, approachTarget);

        Vector3d approachCorrection = PreparePropulsion(request, approachTarget, travel, out bool sliding);

        // Only held input extends a previous launch. A press independently requests a new impulse.
        _releaseHold = JumpModule is { IsHoldingJump: true } held
            && (!request.IsHoldingJump || !JumpTiming.CanExtend(ElapsedTime, held.JumpStartTime, held.HoldDuration));
        // Slide already targets the tangent. A ground-stick impulse would drive it into the ramp.
        if (!sliding)
            ApplyEnvironmentalForces();
        if (request.IsRequestingJump && request.CanAffordJump && CanApplyJumpForce(request.Origin.Y))
            PrepareLaunch(approachCorrection);
        return approachCorrection;
    }

    private Vector3d PreparePropulsion(in TrekRequest request, Vector3d? approachTarget,
        SpatialTravel travel, out bool sliding)
    {
        var correction = ComputePropulsion(request, approachTarget, out sliding);
        if (!travel.IsGuided || !_preparedControl || travel.Allows(ControlledStep(correction), out var retry))
            return correction;

        if (retry != default)
        {
            // Recompute gradual acceleration and axis limits from the accepted velocity.
            // Keep the host speed, grip, flight, swim and jump decisions for this frame.
            var straight = request;
            straight.Direction = retry;
            FrameSlopeAngle = CurrentState.GetSignedSlopeAngle(retry);
            _forceOutput = Handler.Move.FrameVelocity;
            correction = ComputePropulsion(straight, approachTarget, out sliding);
            if (travel.Allows(ControlledStep(correction), out _))
                return correction;
        }

        _forceOutput = default;
        return default;
    }

    private Vector3d ControlledStep(Vector3d correction)
    {
        var step = ResolveLocomotionDisplacement() + correction;
        // Ground stick and airborne vertical momentum belong to physical resolution.
        if (!HasPendingFlight && !IsInLiquid && CurrentState.SlopeAngle == Fixed64.Zero)
            step.Y = default;
        return step;
    }

    private Vector3d ComputePropulsion(in TrekRequest request, Vector3d? approachTarget, out bool sliding)
    {
        if (HasPendingFlight)
        {
            sliding = false;
            _preparedControl = true;
            // As in side-view, a floor correction is not takeoff speed.
            if (IsOnSolid)
                _forceOutput.Y = Fixed64.Zero;
            ApplyDesiredVelocity(GetSteeringVelocity(request, flying: true));
        }
        else
            ComputeMovementForces(request, out sliding);
        return ResolveApproachCorrection(request, approachTarget);
    }

    private Vector3d ResolveApproachCorrection(in TrekRequest request, Vector3d? approachTarget)
    {
        if (!approachTarget.HasValue || !_preparedControl)
            return Vector3d.Zero;

        Vector3d remaining = approachTarget.Value - (request.FootPosition ?? request.Origin);
        Vector3d movement = ResolveLocomotionDisplacement();
        bool horizontalApproach = ConstrainApproachAxes(request, ref remaining, ref movement);

        // Bound controlled approach motion at an exact waypoint. Keep
        // the correction in displacement units: velocity round-tripping loses
        // low bits. Gravity, jumping and platform carry are applied independently.
        if (remaining == movement || remaining == Vector3d.Zero
            || Vector3d.CompareProjection(movement, remaining, remaining) < 0)
        {
            return Vector3d.Zero;
        }

        // A grip owns the climb axes. Shorten its permitted step without supplying
        // a new lateral direction or letting actor facing change the attachment.
        if (HasPendingClimb)
            return Vector3d.Project(remaining, movement.Normalized) - movement;

        Vector3d correction = remaining - movement + LimitApproach(request, remaining, movement, horizontalApproach);
        if (!horizontalApproach)
            return correction;

        Vector3d normal = CurrentState.SurfaceNormal;
        if (IsOnSolid && normal.Y > Fixed64.Zero)
        {
            // Lift the horizontal correction along the sampled support plane,
            // not toward target Y. Divide first to preserve tiny slope steps.
            Vector3d slope = new(normal.X / normal.Y, Fixed64.Zero, normal.Z / normal.Y);
            correction.Y = -Vector3d.Dot(slope, correction);
        }

        return correction;
    }

    // Crossing the waypoint plane can happen with one axis still short, for example
    // a flyer with a low ascent rate. Braking can shorten travel, never add thrust.
    // Transform just the excess so a reachable raw-bit target survives rotation.
    private static Vector3d LimitApproach(in TrekRequest request, Vector3d remaining, Vector3d movement, bool horizontal)
    {
        if (!request.TryGetRotation(out var rotation))
            return ApproachAdjustment(remaining, movement);

        var basis = SteeringBasis(rotation, horizontal);
        var adjustment = ApproachAdjustment(Fixed3x3.InverseTransformDirection(basis, remaining),
            Fixed3x3.InverseTransformDirection(basis, movement));
        return Fixed3x3.TransformDirection(basis, adjustment);
    }

    private static Vector3d ApproachAdjustment(Vector3d remaining, Vector3d movement)
    {
        static Fixed64 Adjust(Fixed64 target, Fixed64 available) =>
            FixedMath.Clamp(target, FixedMath.Min(default, available), FixedMath.Max(default, available)) - target;

        return new Vector3d(Adjust(remaining.X, movement.X), Adjust(remaining.Y, movement.Y), Adjust(remaining.Z, movement.Z));
    }

    private bool ConstrainApproachAxes(in TrekRequest request, ref Vector3d remaining, ref Vector3d movement)
    {
        if (HasPendingFlight)
        {
            ConstrainFlightApproach(request, ref remaining, ref movement);
            return false;
        }
        if (HasPendingClimb)
            return false;

        // Project both operands so waypoint correction cannot add prohibited travel
        // or cancel momentum on that axis. A swimmer can also roll and pitch.
        if (WaterModule is { IsSwimming: true } water)
        {
            if (water.MaxSwimSidewaysSpeed <= Fixed64.Zero)
            {
                if (!request.TryGetRotation(out var rotation))
                {
                    remaining.X = movement.X = Fixed64.Zero;
                    return false;
                }

                var right = (rotation * Vector3d.Right).Normalized;
                remaining -= right * Vector3d.Dot(remaining, right);
                movement -= right * Vector3d.Dot(movement, right);
            }
            return false;
        }

        remaining.Y = Fixed64.Zero;
        movement.Y = Fixed64.Zero;
        var move = Handler.Move;
        if (move.MaxBackwardsSpeed > Fixed64.Zero & move.MaxSidewaysSpeed > Fixed64.Zero)
            return true;

        ConstrainHorizontalApproach(request, move, ref remaining, ref movement);
        return true;
    }

    private static void ConstrainHorizontalApproach(in TrekRequest request, MoveLocomotion move,
        ref Vector3d remaining, ref Vector3d movement)
    {
        // With identity facing the local axes already match world X and Z.
        if (!request.TryGetRotation(out var rotation))
        {
            if (move.MaxSidewaysSpeed <= Fixed64.Zero)
                remaining.X = movement.X = Fixed64.Zero;
            if (move.MaxBackwardsSpeed <= Fixed64.Zero & remaining.Z < Fixed64.Zero)
                remaining.Z = movement.Z = Fixed64.Zero;
            return;
        }

        var forward = HorizontalForward(rotation);
        var distance = Vector3d.Dot(remaining, forward);
        var progress = Vector3d.Dot(movement, forward);
        if (move.MaxBackwardsSpeed <= Fixed64.Zero & distance < Fixed64.Zero)
        {
            remaining -= forward * distance;
            movement -= forward * progress;
        }
        if (move.MaxSidewaysSpeed <= Fixed64.Zero)
        {
            remaining = forward * Vector3d.Dot(remaining, forward);
            movement = forward * Vector3d.Dot(movement, forward);
        }
    }

    private void ConstrainFlightApproach(in TrekRequest request, ref Vector3d remaining, ref Vector3d movement)
    {
        var fly = FlyModule!;
        if (fly.MaxHorizontalSpeed > Fixed64.Zero & fly.MaxAscendSpeed > Fixed64.Zero & fly.MaxDescendSpeed > Fixed64.Zero)
            return;

        // A nearby waypoint must not supply thrust on a disabled axis or cancel drift on it.
        var up = request.Rotation * Vector3d.Up;
        var height = Vector3d.Dot(remaining, up);
        var rise = Vector3d.Dot(movement, up);
        if (fly.MaxHorizontalSpeed == Fixed64.Zero)
        {
            remaining = up * height;
            movement = up * rise;
        }
        if ((height > Fixed64.Zero ? fly.MaxAscendSpeed : fly.MaxDescendSpeed) == Fixed64.Zero)
        {
            remaining -= up * height;
            movement -= up * rise;
        }
    }

    /// <summary>
    /// Computes the movement forces based on the traversal state and applies them to the object.
    /// </summary>
    /// <remarks>
    /// This method determines whether the object is in control, calculates velocity adjustments,
    /// and applies constraints such as slope resistance and airborne drag.
    /// </remarks>
    private void ComputeMovementForces(in TrekRequest frameRequest, out bool sliding)
    {
        // A proposed release on a steep shelf can still abort. Publish Slide only at commit.
        sliding = false;
        bool steep = IsTooSteep(CurrentState.SlopeAngle);
        bool inLimbo = InLimboWithoutControl;
        _preparedControl = !steep && !inLimbo;
        if (inLimbo)
            return;

        ResetDownwardMomentumIfNeeded();

        if (SlideModule is { } slide && CanSlide(steep, slide))
        {
            sliding = true;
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
            slide.IsSliding = CanSlide(steep, slide);
    }

    private bool CanSlide(bool steep, SlideLocomotion slide) =>
        steep && slide.IsEnabled && CurrentState.SurfaceNormal.Y > Fixed64.Zero;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ResetDownwardMomentumIfNeeded()
    {
        if ((!IsOnSolid || WasInGas) && !(IsInLiquid && WaterModule?.IsEnabled == true))
            _forceOutput.Y = Fixed64.Zero;
    }

    private void ApplyEnvironmentalForces()
    {
        Fixed64 gravityStep = Handler.Forces.Gravity * DeltaTime;

        if (IsOnSolid)
        {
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
        if (!HasLaunchAllowance || !_preparedControl)
            return false;

        if (IsFalling)
            return false;

        if (IsInGas && !Handler.Jumps.IsAscent(Handler.Move.FrameVelocity.Y))
            return false;

        if (IsInLiquid && (WaterModule is not { IsEnabled: true, CanBreachWater: true }
            || rootHeight < CurrentState.SurfaceLevel))
            return false;

        return true;
    }

    private bool HasLaunchAllowance => JumpModule is { IsEnabled: true, HasRemainingLaunch: true } && !_nextCooldown.HasValue;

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

        throw new OverflowException("Uncapped fall speed exceeds the representable range.");
    }

    private bool CanFly(in TrekRequest request) =>
        request.IsRequestingFlight && FlyModule is { IsEnabled: true, CanFly: true }
            && !IsInLiquid && CurrentState.Medium != TraversalMedium.Unknown;

    private bool _previousControlledDescent;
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

        // Even a directly supplied PermaLocked platform sample cannot carry a swimmer.
        if (HasPendingFlight || HasPendingClimb || IsInLiquid)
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

    #region Traversal Cancellation

    /// <summary>
    /// Clears the current traversal-finalization requirement without reconciling frame results.
    /// </summary>
    /// <remarks>
    /// This is an explicit recovery escape hatch for hosts that must discard an in-progress traversal.
    /// Before acceptance, discards proposed flight, grip, swim intent, controlled descent, launch, input release and cooldown changes. Other locomotion changes
    /// already made during preparation are not rolled back.
    /// </remarks>
    /// <exception cref="System.InvalidOperationException">A traversal callback is still executing.</exception>
    public void AbortTraversalFrame()
    {
        RequireStandalone();
        DiscardTraversal();
    }

    internal void DiscardTraversal()
    {
        RequireOutsideTraversalCallback();
        CancelTraversal();
    }

    private void CancelTraversal()
    {
        if (TraversalInProgress)
            Handler.Fall.IsControlledDescending = _previousControlledDescent;
        if (_previousSwim.HasValue)
            WaterModule!.IsSwimming = _previousSwim.Value;
        ClearTraversalFrame();
    }

    internal void RequireOutsideTraversalCallback()
    {
        ChronicleGuard.ThrowIfTrue(_executingTraversal || IsDispatching,
            message: "Cannot change traversal or actor identity from a traversal callback.");
    }

    private void ClearTraversalFrame()
    {
        TraversalInProgress = false;
        _pendingTraversal = default;
        FrameSlopeAngle = Fixed64.Zero;
        _forceOutput = Vector3d.Zero;
        HasPendingFlight = false;
        HasPendingClimb = _pendingMantle = _slip = _detach = false;
        _releaseHold = false;
        _launch = Launch.None;
        _nextCooldown = null;
        _previousSwim = null;
        if (WaterModule != null)
            WaterModule.RequestedSwimThisTraversal = false;
        _drift = _carry = default;
    }

    #endregion
}
