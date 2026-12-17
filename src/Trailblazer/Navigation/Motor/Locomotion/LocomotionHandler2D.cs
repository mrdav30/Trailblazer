//=======================================================================
// LocomotionHandler2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Collections.Generic;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <summary>Owns the native planar profile and committed locomotion state for one motor.</summary>
public sealed class LocomotionHandler2D : LocomotionHandlerBase
{
    private (int Id, NavigationPose2D Pose, Vector2d Anchor)? _restoredCarrier;
    private JumpAllowance _jumps;
    internal NavMotor2D Motor { get; }

    /// <summary>Gets the actor's movement module.</summary>
    public MoveLocomotion2D Move => Profile.Move;

    /// <summary>Gets the actor's Platform module in side-view mode.</summary>
    public PlatformLocomotion2D? Platform => Profile.Platform;

    /// <summary>Gets the actor's jump module when installed.</summary>
    public JumpLocomotion2D? Jump => Profile.Jump;

    /// <summary>Gets the actor's Fall module in side-view mode.</summary>
    public FallLocomotion2D? Fall => Profile.Fall;

    /// <summary>Gets the actor's optional side-view Slide module.</summary>
    public SlideLocomotion2D? Slide => Profile.Slide;

    /// <summary>Gets the actor's optional liquid motion and breath module.</summary>
    public WaterLocomotion2D? Water => Profile.Water;

    /// <summary>Gets the actor's optional controlled flight module.</summary>
    public FlyLocomotion2D? Fly => Profile.Fly;

    /// <summary>Gets the actor's optional side-view attachment and mantle module.</summary>
    public ClimbLocomotion2D? Climb => Profile.Climb;

    /// <inheritdoc/>
    public override IEnumerable<ILocomotion> GetLocomotions()
    {
        yield return Move;
        if (Platform != null)
            yield return Platform;
        if (Jump != null)
            yield return Jump;
        if (Fall != null)
            yield return Fall;
        if (Slide != null)
            yield return Slide;
        if (Water != null)
            yield return Water;
        if (Fly != null)
            yield return Fly;
        if (Climb != null)
            yield return Climb;
    }

    private protected override ILocomotion? GetLocomotion(Type type) =>
        type == typeof(MoveLocomotion2D) ? Move : type == typeof(JumpLocomotion2D) ? Jump :
        type == typeof(FallLocomotion2D) ? Fall : type == typeof(PlatformLocomotion2D) ? Platform :
        type == typeof(SlideLocomotion2D) ? Slide : type == typeof(WaterLocomotion2D) ? Water :
        type == typeof(FlyLocomotion2D) ? Fly : type == typeof(ClimbLocomotion2D) ? Climb : null;

    /// <summary>Gets whether continued held input can extend the current jump.</summary>
    public bool IsHoldingJump => Jump?.IsHoldingJump == true;

    /// <summary>Gets whether a cooldown is active at the last committed step.</summary>
    public bool IsCoolingDown => Jump?.IsCoolingDown == true;

    internal LocomotionHandler2D(NavMotor2D motor, NavigationMode2D mode, LocomotionProfile2D profile)
    {
        Motor = motor;
        Mode = mode;
        ApplyProfile(profile);
        SupportStatus = InitialSupportStatus;
    }

    /// <summary>Gets the active profile bound to this handler.</summary>
    public LocomotionProfile2D Profile { get; private set; }

    /// <summary>Gets the velocity carried into the next gradual Move step, excluding physical carry and gravity.</summary>
    /// <remarks>Manual side-view speed is signed along the walkable tangent, stored in X. Guides use planar axes.</remarks>
    public Vector2d MoveVelocity => Move.FrameVelocity;

    internal void ApplyProfile(LocomotionProfile2D profile)
    {
        profile.Validate(Mode);
        // Check all slots before retiring any. A copied profile still references live modules.
        profile.Move.RequireAvailable(this);
        profile.Jump?.RequireAvailable(this);
        profile.Fall?.RequireAvailable(this);
        profile.Platform?.RequireAvailable(this);
        profile.Slide?.RequireAvailable(this);
        profile.Water?.RequireAvailable(this);
        profile.Fly?.RequireAvailable(this);
        profile.Climb?.RequireAvailable(this);
        if (Move != profile.Move)
        {
            profile.Move.Retune(Move);
            ReplaceModule(Move, profile.Move);
        }
        if (Jump != profile.Jump)
        {
            profile.Jump?.Retune(Jump);
            ReplaceModule(Jump, profile.Jump);
        }
        if (profile.Fall != null && Fall != profile.Fall)
        {
            profile.Fall.Controlled = profile.ControlledDescentEnabled && Fall?.Controlled == true;
            ReplaceModule(Fall, profile.Fall);
        }
        if (profile.Platform != null && Platform != profile.Platform)
        {
            // A replacement changes future departures. Never import another actor's flight.
            profile.Platform.ClearState();
            ReplaceModule(Platform, profile.Platform);
        }
        ReplaceModule(Slide, profile.Slide);
        if (Water != profile.Water)
        {
            profile.Water?.Retune(Water);
            ReplaceModule(Water, profile.Water);
        }
        if (Fly != profile.Fly)
        {
            profile.Fly?.Retune(Fly);
            ReplaceModule(Fly, profile.Fly);
        }
        if (Climb != profile.Climb)
        {
            profile.Climb?.Retune(Climb);
            ReplaceModule(Climb, profile.Climb);
        }
        Profile = profile;
        InstalledKinds = profile.InstalledKinds;
    }

    internal void Detach()
    {
        Move.Owner = null;
        if (Platform != null)
            Platform.Owner = null;
        if (Jump != null)
            Jump.Owner = null;
        if (Fall != null)
            Fall.Owner = null;
        if (Slide != null)
            Slide.Owner = null;
        if (Water != null)
            Water.Owner = null;
        if (Fly != null)
            Fly.Owner = null;
        if (Climb != null)
            Climb.Owner = null;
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
    /// <summary>Gets the last host liquid sample, or null after invalidation or unavailable evidence.</summary>
    public NavigationWaterContact2D? WaterContact { get; private set; }

    internal NavigationMode2D Mode { get; }

    private NavigationSupportStatus InitialSupportStatus => Mode == NavigationMode2D.TopDown
        ? NavigationSupportStatus.NotApplicable : NavigationSupportStatus.Unavailable;

    // Flight or swim ascent alone never grants a first launch in midair.
    private bool CanJumpAgain => VerticalVelocity > Fixed64.Zero
        && _jumps.Count > 0 && _jumps.HasRemaining(Profile.Settings.MaxJumpCount);

    internal bool HasJumpSupport => IsGrounded || CanJumpAgain;

    internal void Commit(in NavigationMotionResult2D result, Fixed64 motorVertical, Fixed64 minimumSupportNormalDot,
        Vector2d facing, bool launched)
    {
        bool grounded = IsSupported(result, minimumSupportNormalDot) && motorVertical <= Fixed64.Zero;
        if (Mode == NavigationMode2D.SideView)
        {
            Facing = facing;
            if (Water?.IsInLiquid != true && Climb?.IsClimbing != true)
                CommitJump(motorVertical, launched, grounded);
            VerticalVelocity = grounded ? Fixed64.Zero : motorVertical;
        }
        PublishSupport(result, grounded);
    }

    private void CommitJump(Fixed64 vertical, bool launched, bool grounded)
    {
        // Entering unsupported descent after a launch can start an idle cooldown even during flight.
        bool startCooldown = launched
            ? _jumps.RegisterLaunch(Profile.Settings.MaxJumpCount)
            : StartsJumpFall(vertical, grounded);
        if (startCooldown)
            Jump?.StartCooldown();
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
        WaterContact = null;
        IsGrounded = false;
    }

    internal void ResetMotion()
    {
        Move.ClearState();
        Jump?.ClearState();
        Fall?.ClearState();
        Platform?.ClearState();
        Water?.ClearState();
        Climb?.ClearState();
        Fly?.ClearState();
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

    internal static bool IsSupported(in NavigationMotionResult2D result, Fixed64 minimumSupportNormalDot) =>
        result.Support is NavigationSupport2D support && support.Normal.Y >= minimumSupportNormalDot;

    private void PublishSupport(in NavigationMotionResult2D result, bool grounded)
    {
        _restoredCarrier = null;
        WaterContact = result.Water;
        SupportStatus = result.SupportStatus;
        Support = result.Support;
        IsGrounded = grounded;
        if (Water is { IsInLiquid: true } water)
        {
            Climb?.ClearState();
            IsGrounded = false;
            Move.ClearState();
            VerticalVelocity = Mode == NavigationMode2D.SideView ? water.FrameVelocity.Y : Fixed64.Zero;
        }
        else if (Climb?.IsClimbing == true)
        {
            // Support remains observable, but only a completed exit can attach a carrier.
            IsGrounded = false;
            Move.ClearState();
        }
        else if (!grounded)
            return;

        Fall?.ClearState();
        Platform?.ClearState();
        Fly?.ClearState();
        _jumps.Reset();
        if (Jump != null)
            Jump.State = new JumpState2D { Cooldown = Jump.State.Cooldown };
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
            new NavigationSupport2D(sample.Point, sample.Normal, sample.Friction, rebound), result.Water);
    }
}
