//=======================================================================
// NavMotor2D.Serialization.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <content>Records standalone committed motor state and populates a matching live shell.</content>
public sealed partial class NavMotor2D : IRecordable
{
    private const string RecordKind = "Trailblazer.NavMotor2D";
    private const int RecordSchemaVersion = 15;

    // Chronicler leaves a precreated deep record unchanged when the entry is absent or null.
    internal bool HasLoadedRecord { get; private set; }

    internal NavMotor2D CreateRecordLoadTarget() => new(_context, Mode,
        new NavigationMotionResult2D(Pose, Mode == NavigationMode2D.TopDown
            ? NavigationSupportStatus.NotApplicable : NavigationSupportStatus.Unavailable),
        Handler.Profile.CreateForActor(), _capabilities, _minimumSupportNormalDot);

    internal void RestoreRecordedState(NavMotor2D loaded)
    {
        Turning.RestoreValidatedTurn(loaded.Turning);
        FaceMovement = loaded.FaceMovement;
        Handler.Forces.Restore(loaded.Handler.Forces);
        RestoreMotion(loaded.Pose, loaded.Velocity, loaded.Handler.Profile, loaded.Handler.Facing,
            loaded.Handler.VerticalVelocity, loaded.Handler.JumpCount, loaded.CurrentState.CaptureCarrier());
    }

    void IRecordable.RecordData(IChronicler chronicler)
    {
        EnsureIdle();
        var epoch = CaptureFrame();
        _recording = true;
        try
        {
            RecordMotor(chronicler, epoch);
        }
        finally
        {
            _recording = false;
        }
    }

    private void RecordMotor(IChronicler chronicler, (object Clock, long Frame, long Spawn, ulong WorldReset) epoch)
    {
        bool loading = chronicler.Mode == SerializationMode.Loading;
        // Navigator loads into a detached staging motor before publishing the accepted pose and occupancy.
        if (loading)
            RequireStandalone();
        else
            ResetIfLifetimeChanged((epoch.Clock, epoch.Spawn, epoch.WorldReset));
        RecordShell(chronicler, loading);
        var (turning, faceMovement) = RecordTurning(chronicler, loading);
        var forces = Handler.Forces.RecordOverrides(chronicler);
        // Deep records populate existing instances. Stage into fresh modules until every field passes.
        var modules = loading ? Handler.Profile.CreateForActor() : Handler.Profile;
        LocomotionModule.RecordSlot(chronicler, modules.Move, "Move");
        if (modules.Platform != null)
            LocomotionModule.RecordSlot(chronicler, modules.Platform, "Platform");
        if (modules.Jump != null)
            LocomotionModule.RecordSlot(chronicler, modules.Jump, "Jump");
        if (modules.Fall != null)
            LocomotionModule.RecordSlot(chronicler, modules.Fall, "Fall");
        if (modules.Slide != null)
            LocomotionModule.RecordSlot(chronicler, modules.Slide, "Slide");
        if (modules.Water != null)
            LocomotionModule.RecordSlot(chronicler, modules.Water, "Water");
        if (modules.Fly != null)
            LocomotionModule.RecordSlot(chronicler, modules.Fly, "Fly");
        if (modules.Climb != null)
            LocomotionModule.RecordSlot(chronicler, modules.Climb, "Climb");

        Vector2d? center = Pose.Center;
        Fixed64 rotation = Pose.RotationRadians;
        Vector2d? velocity = Velocity;
        Vector2d facing = Handler.Facing;
        Fixed64? recordedVertical = Handler.VerticalVelocity;
        int jumpCount = Handler.JumpCount;
        var carrier = CurrentState.CaptureCarrier();
        int carrierId = carrier?.Id ?? 0;
        Vector2d carrierCenter = carrier?.Pose.Center ?? default;
        Fixed64 carrierRotation = carrier?.Pose.RotationRadians ?? default;
        Vector2d carrierAnchor = carrier?.Anchor ?? default;
        RecordValues.Look(chronicler, ref center, "Center", null);
        RecordValues.Look(chronicler, ref rotation, "Rotation", Fixed64.Zero);
        RecordValues.Look(chronicler, ref velocity, "Velocity", null);
        RecordValues.Look(chronicler, ref facing, "Facing", Vector2d.Right);
        // A missing center or velocity would silently relocate a grip or restart a climb or fall.
        RecordValues.Look(chronicler, ref recordedVertical, "VerticalVelocity", null);
        ChronicleGuard.ThrowIfTrue(!center.HasValue | !velocity.HasValue | !recordedVertical.HasValue,
            message: "Missing planar motor position or velocity.");
        Fixed64 verticalVelocity = recordedVertical.GetValueOrDefault();
        RecordValues.Look(chronicler, ref jumpCount, "JumpCount", -1);
        ValidateJump(modules.Jump?.State ?? default, jumpCount, verticalVelocity);
        FallLocomotion2D.ValidateMotion(modules.Fall?.Controlled == true, verticalVelocity);
        RecordValues.Look(chronicler, ref carrierId, "CarrierId", 0);
        ChronicleGuard.ThrowIfTrue(carrierId != 0 & modules.Fall?.Start.HasValue == true,
            message: "An attached carrier cannot coexist with an active fall.");
        PlatformLocomotion2D.ValidateMotion(modules.Platform?.FramePlatformVelocity ?? default, jumpCount, carrierId);
        if (modules.Water is { IsInLiquid: true } water)
            ValidateWater(water.State, modules, verticalVelocity, jumpCount, carrierId != 0);
        if (modules.Fly?.Velocity is Vector2d flight)
            ValidateFlight(flight, modules, verticalVelocity, carrierId != 0);
        if (modules.Climb?.IsClimbing == true)
            ValidateClimb(modules, verticalVelocity, jumpCount, carrierId != 0);
        RecordValues.Look(chronicler, ref carrierCenter, "CarrierCenter", Vector2d.Zero);
        RecordValues.Look(chronicler, ref carrierRotation, "CarrierRotation", Fixed64.Zero);
        RecordValues.Look(chronicler, ref carrierAnchor, "CarrierAnchor", Vector2d.Zero);

        ChronicleGuard.ThrowIfTrue(!IsCurrentFrame(epoch), message: "The world changed while recording NavMotor2D.");
        if (!loading)
            return;

        bool sideView = Mode == NavigationMode2D.SideView;
        // Positive side-view speed can outlast Fly or Water removal without any spent jump.
        ChronicleGuard.ThrowIfTrue(rotation < -Fixed64.Pi | rotation >= Fixed64.Pi
            | (sideView & rotation != Fixed64.Zero)
            | (facing != Vector2d.Right & facing != -Vector2d.Right)
            | jumpCount < 0
            | (!sideView & (verticalVelocity != Fixed64.Zero | jumpCount != 0 | facing != Vector2d.Right)),
            message: "Serialized planar pose, facing, or motor continuation is invalid.");
        ChronicleGuard.ThrowIfTrue(carrierId < 0 | carrierRotation < -Fixed64.Pi
            | carrierRotation >= Fixed64.Pi | (!sideView & carrierId != 0)
            | (carrierId == 0 & (carrierCenter != Vector2d.Zero | carrierAnchor != Vector2d.Zero
                | carrierRotation != Fixed64.Zero)), message: "Serialized planar carrier continuation is invalid.");

        Turning.RestoreValidatedTurn(turning);
        FaceMovement = faceMovement;
        // Physical support and carrier registration lifetime come from a fresh host sample.
        Handler.Forces.Restore(forces);
        RestoreMotion(new NavigationPose2D(center.GetValueOrDefault(), rotation), velocity.GetValueOrDefault(),
            modules, facing, verticalVelocity, jumpCount,
            carrierId == 0 ? null : (carrierId, new NavigationPose2D(carrierCenter, carrierRotation), carrierAnchor));
        HasLoadedRecord = true;
    }

    internal void ValidateWater(in WaterState2D state, in LocomotionProfile2D modules, Fixed64 vertical, int jumps, bool attached) =>
        ChronicleGuard.ThrowIfTrue((state.Swimming & (_capabilities & TraversalCapability.Swim) == 0)
            | jumps != 0 | attached | modules.Fly?.IsFlying == true | modules.Climb?.IsClimbing == true
            | ConflictsWithMotion(state.Velocity, modules, vertical),
            message: "Water continuation conflicts with accepted motion or the installed body policy.");

    internal void ValidateFlight(Vector2d velocity, in LocomotionProfile2D modules, Fixed64 vertical, bool attached) =>
        ChronicleGuard.ThrowIfTrue((_capabilities & TraversalCapability.Fly) == 0
            | attached | modules.Water?.IsInLiquid == true | modules.Climb?.IsClimbing == true
            | ConflictsWithMotion(velocity, modules, vertical),
            message: "Flight continuation conflicts with accepted motion or the installed body policy.");

    internal void ValidateClimb(in LocomotionProfile2D modules, Fixed64 vertical, int jumps, bool attached) =>
        ChronicleGuard.ThrowIfTrue((_capabilities & TraversalCapability.Climb) == 0
            | jumps != 0 | attached | modules.Fly?.IsFlying == true | modules.Water?.IsInLiquid == true
            | ConflictsWithMotion(default, modules, vertical),
            message: "Climb continuation conflicts with accepted motion or the installed body policy.");

    private bool ConflictsWithMotion(Vector2d velocity, in LocomotionProfile2D modules, Fixed64 vertical) =>
        (Mode == NavigationMode2D.SideView & velocity.Y != vertical)
        | modules.Move.FrameVelocity != default | modules.Fall?.Controlled == true | modules.Fall?.Start.HasValue == true
        | (modules.Jump?.State.Direction ?? default) != default
        | (modules.Platform?.Velocity ?? default) != Fixed64.Zero;

    internal void ValidateJump(JumpState2D state, int count, Fixed64 vertical) =>
        ChronicleGuard.ThrowIfTrue(state.Start > _context.ElapsedTime
            | (state.Direction != default & count <= 0) | (state.HoldDuration > Fixed64.Zero & vertical <= Fixed64.Zero),
            message: "Jump continuation must match the motor's clock and accepted ascent.");

    private (NavTurning2D, bool) RecordTurning(IChronicler chronicler, bool loading)
    {
        // A later motor validation can fail. Keep the live queue and its owner intact until publication.
        var turning = loading ? new NavTurning2D(_context, Mode) : Turning;
        RecordDeep.Look(chronicler, ref turning, "Turning");
        bool? faceMovement = FaceMovement;
        RecordValues.Look(chronicler, ref faceMovement, "FaceMovement", null);
        ChronicleGuard.ThrowIfTrue(loading && (!turning.HasLoadedRecord || !faceMovement.HasValue),
            message: "Serialized NavMotor2D requires Turning and FaceMovement.");
        return (turning, faceMovement.GetValueOrDefault());
    }

    private void RecordShell(IChronicler chronicler, bool loading)
    {
        string? kind = loading ? null : RecordKind;
        int schema = loading ? 0 : RecordSchemaVersion;
        var settings = Handler.Profile.Settings;
        int kinds = (int)Handler.InstalledKinds;
        var (mode, capabilities, normal) = (Mode, _capabilities, _minimumSupportNormalDot);
        var (speed, jump, jumps) = (settings.MoveSpeed, settings.JumpSpeed, settings.MaxJumpCount);
        RecordValues.Look(chronicler, ref kind, "Kind", null);
        RecordValues.Look(chronicler, ref schema, "SchemaVersion", 0);
        RecordValues.Look(chronicler, ref kinds, "InstalledKinds", 0);
        RecordValues.Look(chronicler, ref mode, "Mode", default);
        RecordValues.Look(chronicler, ref capabilities, "Capabilities", TraversalCapability.None);
        RecordValues.Look(chronicler, ref normal, "MinimumSupportNormalDot", Fixed64.Zero);
        RecordValues.Look(chronicler, ref speed, "MoveSpeed", Fixed64.Zero);
        RecordValues.Look(chronicler, ref jump, "JumpSpeed", Fixed64.Zero);
        RecordValues.Look(chronicler, ref jumps, "MaxJumpCount", 0);

        if (loading)
        {
            ChronicleGuard.ThrowIfTrue(kind != RecordKind | schema != RecordSchemaVersion,
                message: "Serialized NavMotor2D kind or schema is unsupported.");
            ChronicleGuard.ThrowIfTrue(kinds != (int)Handler.InstalledKinds
                | !(mode, capabilities, normal).Equals((Mode, _capabilities, _minimumSupportNormalDot))
                | !(speed, jump, jumps).Equals((settings.MoveSpeed, settings.JumpSpeed, settings.MaxJumpCount)),
                message: "Serialized NavMotor2D must exactly match the configured mode, capabilities, and tuning.");
        }
    }
}
