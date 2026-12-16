//=======================================================================
// LocomotionHandler2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <summary>Owns the native planar profile and committed locomotion state for one motor.</summary>
public sealed class LocomotionHandler2D
{
    private (int Id, NavigationPose2D Pose, Vector2d Anchor)? _restoredCarrier;
    private JumpAllowance _jumps;
    internal JumpState2D Jump;

    /// <summary>Gets whether continued held input can extend the current jump.</summary>
    public bool IsHoldingJump => Jump.HoldDuration > Fixed64.Zero;

    /// <summary>Gets whether a cooldown is active at the last committed step.</summary>
    public bool IsCoolingDown => Jump.Cooldown.HasValue;

    internal LocomotionHandler2D(NavigationMode2D mode, LocomotionProfile2D profile)
    {
        Mode = mode;
        Profile = profile;
        SupportStatus = InitialSupportStatus;
    }

    /// <summary>Gets the active profile bound to this handler.</summary>
    public LocomotionProfile2D Profile { get; private set; }

    /// <summary>Gets the velocity carried into the next gradual Move step, excluding physical carry and gravity.</summary>
    /// <remarks>Manual side-view speed is signed along the walkable tangent, stored in X. Guides use planar axes.</remarks>
    public Vector2d MoveVelocity { get; internal set; }

    internal void ApplyProfile(LocomotionProfile2D profile)
    {
        profile.Validate(Mode);
        if (profile.Move == null)
            MoveVelocity = default;
        if (profile.Jump == null)
            Jump = default;
        // The profile controls future motion. Accepted velocity and spent launches belong to this actor.
        Profile = profile;
    }

    internal Vector2d Facing { get; private set; } = Vector2d.Right;
    internal Fixed64 VerticalVelocity { get; private set; }
    internal int JumpCount => _jumps.Count;
    /// <summary>Gets the status of the last committed physical support sample.</summary>
    public NavigationSupportStatus SupportStatus { get; private set; }
    /// <summary>Gets the last committed support witness when available.</summary>
    public NavigationSupport2D? Support { get; private set; }
    /// <summary>Gets whether the last support sample grounded the motor.</summary>
    public bool IsGrounded { get; private set; }
    internal NavigationMode2D Mode { get; }

    private NavigationSupportStatus InitialSupportStatus => Mode == NavigationMode2D.TopDown
        ? NavigationSupportStatus.NotApplicable : NavigationSupportStatus.Unavailable;

    private bool CanJumpAgain => VerticalVelocity > Fixed64.Zero && _jumps.HasRemaining(Profile.Settings.MaxJumpCount);

    internal bool CanStartJump(in NavigationInput2D input, TraversalCapability capabilities) =>
        input.JumpRequested && !input.BlockJump
        && (IsGrounded || CanJumpAgain)
        && (capabilities & TraversalCapability.Jump) != 0 && Profile.JumpEnabled;

    internal void Commit(in NavigationMotionResult2D result, Fixed64 motorVertical, Fixed64 minimumSupportNormalDot,
        Vector2d facing, bool preparedJump)
    {
        bool grounded = IsSupported(result, minimumSupportNormalDot) && motorVertical <= Fixed64.Zero;
        if (Mode == NavigationMode2D.SideView)
        {
            Facing = facing;
            CommitJump(motorVertical, preparedJump, grounded);
            VerticalVelocity = grounded ? Fixed64.Zero : motorVertical;
        }
        PublishSupport(result, grounded);
    }

    private void CommitJump(Fixed64 vertical, bool preparedJump, bool grounded)
    {
        // The final launch starts cooldown. Entering a fall after any launch starts it if idle.
        bool startCooldown = preparedJump && vertical > Fixed64.Zero
            ? _jumps.RegisterLaunch(Profile.Settings.MaxJumpCount)
            : StartsJumpFall(vertical, grounded);
        if (startCooldown && Profile.Jump is JumpLocomotion2D tuning && tuning.CooldownTime > Fixed64.Zero)
            Jump.Cooldown = Fixed64.Zero;
    }

    private bool StartsJumpFall(Fixed64 vertical, bool grounded) =>
        !grounded && vertical < Fixed64.Zero && VerticalVelocity >= Fixed64.Zero && _jumps.Count > 0 && !IsCoolingDown;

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
        MoveVelocity = default;
        Jump = default;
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
        {
            _jumps.Reset();
            Jump = new JumpState2D { Cooldown = Jump.Cooldown };
        }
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
}
