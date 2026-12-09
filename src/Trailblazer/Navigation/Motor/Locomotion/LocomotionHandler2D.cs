//=======================================================================
// LocomotionHandler2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <summary>Owns the native planar locomotion configuration and motion state for one Navigator2D.</summary>
/// <remarks>The Navigator drives frame preparation and commit through its host resolver.</remarks>
public sealed class LocomotionHandler2D
{
    private readonly NavigationMode2D _mode;
    private JumpAllowance _jumps;
    private Fixed64 _preparedVertical;
    private bool _preparedJump;
    private Vector2d _preparedFacing;
    private (int Id, NavigationPose2D Pose, Vector2d Anchor)? _restoredCarrier;

    internal LocomotionHandler2D(NavigationMode2D mode, LocomotionProfile2D profile)
    {
        _mode = mode;
        Profile = profile;
        SupportStatus = InitialSupportStatus;
    }

    /// <summary>Gets the active profile bound to this handler.</summary>
    public LocomotionProfile2D Profile { get; private set; }

    internal void ApplyProfile(LocomotionProfile2D profile)
    {
        profile.Settings.Validate(_mode);
        // The profile controls future motion. Accepted velocity and spent launches belong to this actor.
        Profile = profile;
    }

    internal Vector2d Facing { get; private set; } = Vector2d.Right;
    internal Fixed64 VerticalVelocity { get; private set; }
    internal int JumpCount => _jumps.Count;
    internal NavigationSupportStatus SupportStatus { get; private set; }
    internal NavigationSupport2D? Support { get; private set; }
    internal bool IsGrounded { get; private set; }
    internal Vector2d PreparedCarry { get; set; }

    private NavigationSupportStatus InitialSupportStatus => _mode == NavigationMode2D.TopDown
        ? NavigationSupportStatus.NotApplicable : NavigationSupportStatus.Unavailable;

    internal Fixed64 MoveDistance(Fixed64 deltaTime) => Multiply(Profile.Settings.MoveSpeed, deltaTime);

    internal void BeginFrame()
    {
        _preparedFacing = Facing;
        PreparedCarry = Vector2d.Zero;
        _preparedVertical = VerticalVelocity;
        _preparedJump = false;
    }

    internal bool CanStartJump(in NavigationInput2D input, TraversalCapability capabilities) =>
        input.JumpRequested && !input.BlockJump
        && (IsGrounded || (_jumps.HasRemaining(Profile.Settings.MaxJumpCount) && VerticalVelocity > Fixed64.Zero))
        && (capabilities & TraversalCapability.Jump) != 0 && Profile.JumpEnabled;

    internal NavigationPose2D PrepareTopDownTarget(Vector2d center, NavigationPose2D pose,
        in NavigationInput2D input, Fixed64 deltaTime)
    {
        Vector2d intent = input.Facing ?? input.Move ?? (center - pose.Center);
        Fixed64 rotation = pose.RotationRadians;
        Fixed64 turnRate = Profile.Settings.TurnRateRadians;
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

        var settings = Profile.Settings;
        _preparedJump = CanStartJump(input, capabilities);
        _preparedVertical = _preparedJump ? settings.JumpSpeed : VerticalVelocity;
        if (!IsGrounded || _preparedJump)
        {
            if (!Fixed64.TryMultiplyAdd(-settings.Gravity, deltaTime, _preparedVertical, out _preparedVertical))
                throw new OverflowException("The vertical motor speed is outside the representable plane.");
            return Add(center, new Vector2d(Fixed64.Zero, Multiply(_preparedVertical, deltaTime)));
        }

        NavigationSupport2D support = Support!.Value;
        // Preserve speed along the walkable tangent rather than adding energy on slopes.
        Fixed64 travel = center.X - previousCenter.X;
        return Add(previousCenter, new Vector2d(Multiply(travel, support.Normal.Y), Multiply(travel, -support.Normal.X)));
    }

    internal Vector2d ApplyPreparedCarry(Vector2d center) =>
        PreparedCarry != Vector2d.Zero ? Add(center, PreparedCarry) : center;

    internal Fixed64 ResolveVertical(Fixed64 acceptedVerticalDisplacement, Fixed64 invDeltaTime, bool actionFrame)
    {
        if (_mode == NavigationMode2D.TopDown || actionFrame)
            return Fixed64.Zero;
        if (!Fixed64.TrySubtract(acceptedVerticalDisplacement, PreparedCarry.Y, out Fixed64 voluntary))
            throw new OverflowException("The accepted motor displacement is outside the representable plane.");
        Fixed64 acceptedSpeed = Multiply(voluntary, invDeltaTime);
        // A clipped ceiling must stop ascent; host slope corrections must not become jump energy.
        if (_preparedVertical > Fixed64.Zero)
            return FixedMath.Clamp(acceptedSpeed, Fixed64.Zero, _preparedVertical);
        return _preparedVertical;
    }

    internal void Commit(in NavigationMotionResult2D result, Fixed64 motorVertical, Fixed64 minimumSupportNormalDot)
    {
        bool grounded = IsSupported(result, minimumSupportNormalDot) && motorVertical <= Fixed64.Zero;
        if (_mode == NavigationMode2D.SideView)
        {
            Facing = _preparedFacing;
            VerticalVelocity = grounded ? Fixed64.Zero : motorVertical;
            if (_preparedJump && motorVertical > Fixed64.Zero)
                _jumps.RegisterLaunch();
        }
        PublishSupport(result, grounded);
    }

    internal void RefreshSupport(in NavigationMotionResult2D result, Fixed64 minimumSupportNormalDot)
    {
        bool grounded = IsSupported(result, minimumSupportNormalDot) && VerticalVelocity <= Fixed64.Zero;
        if (grounded)
            VerticalVelocity = Fixed64.Zero;
        PublishSupport(RebindRestoredCarrier(result, grounded), grounded);
    }

    internal void InvalidateSupport()
    {
        _restoredCarrier = null;
        SupportStatus = InitialSupportStatus;
        Support = null;
        IsGrounded = false;
    }

    internal void ResetMotion()
    {
        VerticalVelocity = Fixed64.Zero;
        _jumps.Reset();
    }

    internal (int Id, NavigationPose2D Pose, Vector2d Anchor)? CaptureCarrier()
    {
        if (IsGrounded && Support!.Value.Carrier is NavigationCarrier2D sampled)
            return (sampled.StableId, sampled.Pose, sampled.LocalAnchor);
        return _restoredCarrier;
    }

    internal void RestoreMotion(Vector2d facing, Fixed64 verticalVelocity, int jumpCount,
        (int Id, NavigationPose2D Pose, Vector2d Anchor)? carrier)
    {
        Facing = facing;
        VerticalVelocity = verticalVelocity;
        _jumps.Count = jumpCount;
        _restoredCarrier = carrier;
    }

    private static bool IsSupported(in NavigationMotionResult2D result, Fixed64 minimumSupportNormalDot) =>
        result.Support is NavigationSupport2D support && support.Normal.Y >= minimumSupportNormalDot;

    private void PublishSupport(in NavigationMotionResult2D result, bool grounded)
    {
        _restoredCarrier = null;
        if (grounded)
            _jumps.Reset();
        SupportStatus = result.SupportStatus;
        Support = result.Support;
        IsGrounded = grounded;
    }

    private NavigationMotionResult2D RebindRestoredCarrier(in NavigationMotionResult2D result, bool grounded)
    {
        if (!grounded || _restoredCarrier is not { } prior)
            return result;
        var sample = result.Support!.Value;
        if (sample.Carrier is not NavigationCarrier2D fresh || (fresh.StableId != prior.Id
                | fresh.Pose.Center != prior.Pose.Center | fresh.Pose.RotationRadians != prior.Pose.RotationRadians))
            return result;
        var rebound = new NavigationCarrier2D(fresh.StableId, fresh.Lifetime, fresh.Pose, prior.Anchor);
        return new NavigationMotionResult2D(result.Accepted, result.SupportStatus,
            new NavigationSupport2D(sample.Point, sample.Normal, sample.Friction, rebound));
    }

    private static Fixed64 Multiply(Fixed64 value, Fixed64 factor)
    {
        if (!Fixed64.TryMultiplyAdd(value, factor, Fixed64.Zero, out Fixed64 result))
            throw new OverflowException("The motor target is outside the representable plane.");
        return result;
    }

    internal static Vector2d Add(Vector2d left, Vector2d right)
    {
        if (!Vector2d.TryAdd(left, right, out Vector2d result))
            throw new OverflowException("The motor target is outside the representable plane.");
        return result;
    }
}
