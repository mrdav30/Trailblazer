//=======================================================================
// NavMotor2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <summary>Stages a planar motor step and reconciles the host's accepted motion.</summary>
/// <remarks>The owning Navigator stores this motor inline and controls the frame transaction.</remarks>
internal struct NavMotor2D
{
    private Fixed64 _preparedInvDelta;
    private Fixed64 _preparedVertical;
    private Vector2d _preparedFacing;
    private bool _preparedJump;

    internal NavMotor2D(NavigationMode2D mode, LocomotionProfile2D profile) =>
        Locomotion = new LocomotionHandler2D(mode, profile);

    internal readonly LocomotionHandler2D Locomotion { get; }
    internal Vector2d PreparedCarry { readonly get; set; }

    internal void BeginFrame(Fixed64 invDeltaTime)
    {
        _preparedInvDelta = invDeltaTime;
        _preparedFacing = Locomotion.Facing;
        PreparedCarry = Vector2d.Zero;
        _preparedVertical = Locomotion.VerticalVelocity;
        _preparedJump = false;
    }

    internal readonly Fixed64 MoveDistance(Fixed64 deltaTime) => Multiply(Locomotion.Profile.Settings.MoveSpeed, deltaTime);

    internal readonly Vector2d PrepareManualCenter(Vector2d center, Vector2d direction, Fixed64 deltaTime)
    {
        Fixed64 distance = MoveDistance(deltaTime);
        return Add(center, LimitRoundedStep(direction * distance, distance));
    }

    internal readonly NavigationPose2D PrepareTopDownTarget(Vector2d center, NavigationPose2D pose,
        in NavigationInput2D input, Fixed64 deltaTime)
    {
        Vector2d intent = input.Facing ?? input.Move ?? (center - pose.Center);
        Fixed64 rotation = pose.RotationRadians;
        Fixed64 turnRate = Locomotion.Profile.Settings.TurnRateRadians;
        if (intent != Vector2d.Zero && turnRate > Fixed64.Zero)
        {
            Fixed64 angle = FixedMath.Atan2(intent.Y, intent.X);
            Fixed64 difference = new NavigationPose2D(default, angle - rotation).RotationRadians;
            Fixed64 limit = Multiply(turnRate, deltaTime);
            rotation += FixedMath.Clamp(difference, -limit, limit);
        }
        return new NavigationPose2D(center, rotation);
    }

    internal Vector2d PrepareSideViewCenter(Vector2d center, Vector2d previousCenter, in NavigationInput2D input,
        Fixed64 deltaTime, TraversalCapability capabilities, bool guidedStagePrepared)
    {
        Vector2d intent = input.Facing ?? input.Move ?? (center - previousCenter);
        if (intent.X != Fixed64.Zero)
            _preparedFacing = intent.X < Fixed64.Zero ? -Vector2d.Right : Vector2d.Right;
        if (guidedStagePrepared)
        {
            _preparedVertical = Fixed64.Zero;
            return center;
        }

        var settings = Locomotion.Profile.Settings;
        _preparedJump = Locomotion.CanStartJump(input, capabilities);
        _preparedVertical = _preparedJump ? settings.JumpSpeed : Locomotion.VerticalVelocity;
        if (!Locomotion.IsGrounded || _preparedJump)
        {
            _preparedVertical = StepVertical(input.ControlledDescentRequested, settings.Gravity, deltaTime);
            return Add(center, new Vector2d(Fixed64.Zero, Multiply(_preparedVertical, deltaTime)));
        }

        NavigationSupport2D support = Locomotion.Support!.Value;
        // Preserve speed along the walkable tangent rather than adding energy on slopes.
        Fixed64 travel = center.X - previousCenter.X;
        return Add(previousCenter, new Vector2d(Multiply(travel, support.Normal.Y), Multiply(travel, -support.Normal.X)));
    }

    private readonly Fixed64 StepVertical(bool controlledDescentRequested, Fixed64 gravity, Fixed64 deltaTime)
    {
        if (controlledDescentRequested && _preparedVertical < Fixed64.Zero)
        {
            var profile = Locomotion.Profile;
            if (profile.ControlledDescentEnabled)
            {
                return ControlledDescent.Step(_preparedVertical, profile.ControlledDescentTerminalSpeed,
                    profile.ControlledDescentDeceleration, deltaTime, gravity * deltaTime);
            }
        }

        if (!Fixed64.TryMultiplyAdd(-gravity, deltaTime, _preparedVertical, out Fixed64 velocity))
            throw new OverflowException("The vertical motor speed is outside the representable plane.");
        return velocity;
    }

    internal readonly Vector2d ApplyPreparedCarry(Vector2d center) =>
        PreparedCarry != Vector2d.Zero ? Add(center, PreparedCarry) : center;

    private readonly Fixed64 ResolveVertical(Fixed64 acceptedVerticalDisplacement, bool actionFrame)
    {
        if (Locomotion.Mode == NavigationMode2D.TopDown || actionFrame)
            return Fixed64.Zero;
        if (!Fixed64.TrySubtract(acceptedVerticalDisplacement, PreparedCarry.Y, out Fixed64 voluntary))
            throw new OverflowException("The accepted motor displacement is outside the representable plane.");
        Fixed64 acceptedSpeed = Multiply(voluntary, _preparedInvDelta);
        // A clipped ceiling must stop ascent; host slope corrections must not become jump energy.
        if (_preparedVertical > Fixed64.Zero)
            return FixedMath.Clamp(acceptedSpeed, Fixed64.Zero, _preparedVertical);
        return _preparedVertical;
    }

    internal static Vector2d GetCarrierDisplacement(in NavigationCarrier2D carrier, in NavigationPose2D current)
    {
        if (current.Center == carrier.Pose.Center && current.RotationRadians == carrier.Pose.RotationRadians)
            return Vector2d.Zero;
        if (!Vector2d.TryGetRelativeOffset(current.Center, carrier.LocalAnchor, current.RotationRadians,
            carrier.Pose.Center, carrier.LocalAnchor, carrier.Pose.RotationRadians, out var carry))
            throw new OverflowException("The carrier displacement is outside the representable plane.");
        return carry;
    }

    internal readonly Vector2d Reconcile(Vector2d previousCenter, Vector2d acceptedCenter, bool actionFrame,
        out Fixed64 motorVertical)
    {
        if (!Vector2d.TrySubtract(acceptedCenter, previousCenter, out Vector2d displacement)
            || !Fixed64.TryMultiplyAdd(displacement.X, _preparedInvDelta, Fixed64.Zero, out Fixed64 x)
            || !Fixed64.TryMultiplyAdd(displacement.Y, _preparedInvDelta, Fixed64.Zero, out Fixed64 z))
            throw new OverflowException("The accepted displacement or velocity is outside the representable plane.");

        motorVertical = ResolveVertical(displacement.Y, actionFrame);
        return new Vector2d(x, z);
    }

    internal readonly void Commit(in NavigationMotionResult2D result, Fixed64 motorVertical, Fixed64 minimumSupportNormalDot) =>
        Locomotion.Commit(result, motorVertical, minimumSupportNormalDot, _preparedFacing, _preparedJump);

    internal static Vector2d LimitRoundedStep(Vector2d step, Fixed64 distance)
    {
        if (Vector2d.CompareDistanceSquared(Vector2d.Zero, step, Vector2d.Zero, new Vector2d(distance, Fixed64.Zero)) > 0)
        {
            // One final rounding can enlarge each component by at most half a raw unit.
            step -= Vector2d.Sign(step) * Fixed64.MinIncrement;
        }
        return step;
    }

    private static Fixed64 Multiply(Fixed64 value, Fixed64 factor)
    {
        if (!Fixed64.TryMultiplyAdd(value, factor, Fixed64.Zero, out Fixed64 result))
            throw new OverflowException("The motor target is outside the representable plane.");
        return result;
    }

    private static Vector2d Add(Vector2d left, Vector2d right)
    {
        if (!Vector2d.TryAdd(left, right, out Vector2d result))
            throw new OverflowException("The motor target is outside the representable plane.");
        return result;
    }
}
