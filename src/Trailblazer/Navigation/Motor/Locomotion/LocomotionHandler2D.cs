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

/// <summary>Owns the native planar profile and committed locomotion state for one motor.</summary>
public sealed class LocomotionHandler2D : LocomotionHandlerBase
{
    internal override MotorSignal ActiveControl =>
        ActiveControls(Fly?.IsFlying == true, Water?.IsSwimming == true, Climb?.IsClimbing == true);

    internal NavMotor2D Motor { get; }

    internal override void RequireIdleActor() => Motor.RequireIdleActor();

    internal override void Dispatch(in MotorNotifications notifications) => Motor.Dispatch(notifications);

    /// <summary>Gets the actor's movement module.</summary>
    public MoveLocomotion2D Move => _profile.Move;

    /// <summary>Gets the actor's Platform module in side-view mode.</summary>
    public PlatformLocomotion2D? Platform => _profile.Platform;

    /// <summary>Gets the actor's jump module when installed.</summary>
    public JumpLocomotion2D? Jump => _profile.Jump;

    /// <summary>Gets the actor's Fall module in side-view mode.</summary>
    public FallLocomotion2D? Fall => _profile.Fall;

    /// <summary>Gets the actor's optional side-view Slide module.</summary>
    public SlideLocomotion2D? Slide => _profile.Slide;

    /// <summary>Gets the actor's optional liquid motion and breath module.</summary>
    public WaterLocomotion2D? Water => _profile.Water;

    /// <summary>Gets the actor's optional controlled flight module.</summary>
    public FlyLocomotion2D? Fly => _profile.Fly;

    /// <summary>Gets the actor's optional side-view attachment and mantle module.</summary>
    public ClimbLocomotion2D? Climb => _profile.Climb;

    private protected override LocomotionModule? ModuleAt(int index) => index switch
    {
        0 => Move,
        1 => Platform,
        2 => Jump,
        3 => Fall,
        4 => Slide,
        5 => Water,
        6 => Fly,
        _ => Climb,
    };

    private protected override ILocomotion? GetLocomotion(Type type) =>
        type == typeof(MoveLocomotion2D) ? Move : type == typeof(JumpLocomotion2D) ? Jump :
        type == typeof(FallLocomotion2D) ? Fall : type == typeof(PlatformLocomotion2D) ? Platform :
        type == typeof(SlideLocomotion2D) ? Slide : type == typeof(WaterLocomotion2D) ? Water :
        type == typeof(FlyLocomotion2D) ? Fly : type == typeof(ClimbLocomotion2D) ? Climb : null;

    /// <summary>Gets whether continued held input can extend the current jump.</summary>
    public bool IsHoldingJump => Jump?.IsHoldingJump == true;

    /// <summary>Gets whether a cooldown is active at the last committed step.</summary>
    public bool IsCoolingDown => Jump?.IsCoolingDown == true;

    internal LocomotionHandler2D(NavMotor2D motor, NavigationMode2D mode, LocomotionProfile2D profile, WorldForces environment)
    {
        Environment = environment;
        Motor = motor;
        Mode = mode;
        ApplyProfile(profile);
    }

    /// <summary>Gets the active profile bound to this handler.</summary>
    public LocomotionProfile2D Profile => _profile;
    private LocomotionProfile2D _profile;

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
            profile.Fall.Start = profile.Fall.IsEnabled ? Fall?.Start : null;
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
        _profile = profile;
        InstalledKinds = profile.InstalledKinds;
    }

    internal void Detach()
    {
        // Transfer staged modules without clearing the state just validated.
        for (int index = 0; index < SlotCount; index++)
            if (ModuleAt(index) is { } module)
                module.Owner = null;
    }

    internal Vector2d Facing { get; private set; } = Vector2d.Right;
    internal Fixed64 VerticalVelocity { get; private set; }
    internal NavigationMode2D Mode { get; }

    // Flight or swim ascent alone never grants a first launch in midair.
    private bool CanJumpAgain => Jumps.IsAscent(VerticalVelocity)
        && Jumps.HasRemaining(_profile.Settings.MaxJumpCount);

    internal bool HasJumpSupport => Motor.CurrentState.IsGrounded || CanJumpAgain;

    internal bool Commit(Fixed64 motorVertical, bool grounded, Vector2d facing, bool launched)
    {
        if (Mode == NavigationMode2D.SideView)
        {
            Facing = facing;
            if (Water?.IsInLiquid != true && Climb?.IsClimbing != true)
            {
                CommitJump(motorVertical, launched, grounded);
                // Store the drop even when a listener first subscribes mid-fall.
                if (!grounded && Fall!.IsEnabled)
                    Fall.AcceptHeight(Motor.Pose.Center.Y, motorVertical, launched || Fly?.IsFlying == true);
            }
            VerticalVelocity = grounded ? Fixed64.Zero : motorVertical;
        }
        return ReconcileSupport(grounded);
    }

    private void CommitJump(Fixed64 vertical, bool launched, bool grounded)
    {
        // Entering unsupported descent after a launch can start an idle cooldown even during flight.
        bool startCooldown = launched
            ? Jumps.RegisterLaunch(_profile.Settings.MaxJumpCount)
            : StartsJumpFall(vertical, grounded);
        if (startCooldown)
            Jump?.StartCooldown();
    }

    private bool StartsJumpFall(Fixed64 vertical, bool grounded) =>
        !grounded && Jumps.StartsFall(VerticalVelocity, vertical) && !IsCoolingDown;

    internal bool RefreshSupport(bool grounded)
    {
        if (grounded)
            VerticalVelocity = Fixed64.Zero;
        return ReconcileSupport(grounded);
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
        Jumps.Reset();
    }

    internal void RestoreMotion(Vector2d facing, Fixed64 verticalVelocity, int jumpCount)
    {
        Facing = facing;
        VerticalVelocity = verticalVelocity;
        Jumps.Count = jumpCount;
    }

    // Modules can suppress grounding without discarding a physical floor witness.
    private bool ReconcileSupport(bool grounded)
    {
        if (Water is { IsInLiquid: true } water)
        {
            Climb?.ClearState();
            grounded = false;
            Move.ClearState();
            VerticalVelocity = Mode == NavigationMode2D.SideView ? water.FrameVelocity.Y : Fixed64.Zero;
        }
        else if (Climb?.IsClimbing == true)
        {
            // Support remains observable, but only a completed exit can attach a carrier.
            grounded = false;
            Move.ClearState();
        }
        else if (!grounded)
            return false;

        Fall?.ClearState();
        Platform?.ClearState();
        Fly?.ClearState();
        Jumps.Reset();
        if (Jump is { UsesImpulse: true } jump)
            jump.State = new JumpState2D { Cooldown = jump.State.Cooldown };
        return grounded;
    }
}
