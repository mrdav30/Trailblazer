//=======================================================================
// NavMotor2D.Serialization.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <content>Records standalone committed motor state and populates a matching live shell.</content>
public sealed partial class NavMotor2D : IRecordable
{
    private const string RecordKind = "Trailblazer.NavMotor2D";
    private const int RecordSchemaVersion = 4;

    // Chronicler leaves a precreated deep record unchanged when the entry is absent or null.
    internal bool HasLoadedRecord { get; private set; }

    internal NavMotor2D CreateRecordLoadTarget() => new(_context, Mode,
        new NavigationMotionResult2D(Pose, Mode == NavigationMode2D.TopDown
            ? NavigationSupportStatus.NotApplicable : NavigationSupportStatus.Unavailable),
        Locomotion.Profile, _capabilities, _minimumSupportNormalDot);

    internal void RestoreRecordedState(NavMotor2D loaded) =>
        RestoreMotion(loaded.Pose, loaded.Velocity, loaded.Locomotion.MoveVelocity, loaded.Locomotion.Facing,
            loaded.Locomotion.VerticalVelocity, loaded.Locomotion.JumpCount, loaded.Locomotion.Jump, loaded.Locomotion.CaptureCarrier());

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
        if (!loading)
            ResetIfLifetimeChanged((epoch.Clock, epoch.Spawn, epoch.WorldReset));
        RecordShell(chronicler, loading);
        Vector2d moveVelocity = RecordMove(chronicler);

        Vector2d center = Pose.Center;
        Fixed64 rotation = Pose.RotationRadians;
        Vector2d velocity = Velocity;
        Vector2d facing = Locomotion.Facing;
        Fixed64 verticalVelocity = Locomotion.VerticalVelocity;
        int jumpCount = Locomotion.JumpCount;
        var carrier = Locomotion.CaptureCarrier();
        int carrierId = carrier?.Id ?? 0;
        Vector2d carrierCenter = carrier?.Pose.Center ?? default;
        Fixed64 carrierRotation = carrier?.Pose.RotationRadians ?? default;
        Vector2d carrierAnchor = carrier?.Anchor ?? default;
        RecordValues.Look(chronicler, ref center, "Center", Vector2d.Zero);
        RecordValues.Look(chronicler, ref rotation, "Rotation", Fixed64.Zero);
        RecordValues.Look(chronicler, ref velocity, "Velocity", Vector2d.Zero);
        RecordValues.Look(chronicler, ref facing, "Facing", Vector2d.Right);
        RecordValues.Look(chronicler, ref verticalVelocity, "VerticalVelocity", Fixed64.Zero);
        RecordValues.Look(chronicler, ref jumpCount, "JumpCount", -1);
        var jumpState = RecordJump(chronicler, jumpCount, verticalVelocity);
        RecordValues.Look(chronicler, ref carrierId, "CarrierId", 0);
        RecordValues.Look(chronicler, ref carrierCenter, "CarrierCenter", Vector2d.Zero);
        RecordValues.Look(chronicler, ref carrierRotation, "CarrierRotation", Fixed64.Zero);
        RecordValues.Look(chronicler, ref carrierAnchor, "CarrierAnchor", Vector2d.Zero);

        ChronicleGuard.ThrowIfTrue(!IsCurrentFrame(epoch), message: "The world changed while recording NavMotor2D.");
        if (!loading)
            return;

        bool sideView = Mode == NavigationMode2D.SideView;
        // Profile changes affect later launches, so the saved ascent can outlast the current allowance.
        ChronicleGuard.ThrowIfTrue(rotation < -Fixed64.Pi | rotation >= Fixed64.Pi
            | (sideView & rotation != Fixed64.Zero)
            | (facing != Vector2d.Right & facing != -Vector2d.Right)
            | jumpCount < 0 | (verticalVelocity > Fixed64.Zero & jumpCount == 0)
            | (!sideView & (verticalVelocity != Fixed64.Zero | jumpCount != 0 | facing != Vector2d.Right)),
            message: "Serialized planar pose, facing, or motor continuation is invalid.");
        ChronicleGuard.ThrowIfTrue(carrierId < 0 | carrierRotation < -Fixed64.Pi
            | carrierRotation >= Fixed64.Pi | (!sideView & carrierId != 0)
            | (carrierId == 0 & (carrierCenter != Vector2d.Zero | carrierAnchor != Vector2d.Zero
                | carrierRotation != Fixed64.Zero)), message: "Serialized planar carrier continuation is invalid.");

        // Physical support and carrier registration lifetime come from a fresh host sample.
        Locomotion.InvalidateSupport();
        RestoreMotion(new NavigationPose2D(center, rotation), velocity, moveVelocity, facing, verticalVelocity, jumpCount, jumpState,
            carrierId == 0 ? null : (carrierId, new NavigationPose2D(carrierCenter, carrierRotation), carrierAnchor));
        HasLoadedRecord = true;
    }

    private JumpState2D RecordJump(IChronicler chronicler, int count, Fixed64 vertical)
    {
        var tuning = Locomotion.Profile.Jump;
        // All-zero tuning is a valid impulse profile. Negative values identify settings-only jumps.
        var expected = tuning == null
            ? (-Fixed64.One, -Fixed64.One, -Fixed64.One)
            : (tuning.ExtraJumpHeight, tuning.CooldownTime, tuning.PerpendicularJumpAmount);
        var (height, duration, influence) = expected;
        RecordValues.Look(chronicler, ref height, "ExtraJumpHeight", -Fixed64.Two);
        RecordValues.Look(chronicler, ref duration, "CooldownTime", -Fixed64.Two);
        RecordValues.Look(chronicler, ref influence, "PerpendicularJumpAmount", -Fixed64.Two);
        ChronicleGuard.ThrowIfTrue(!expected.Equals((height, duration, influence)),
            message: "Serialized planar Jump tuning must match the installed profile.");
        if (tuning == null)
            return default;

        var state = Locomotion.Jump;
        Fixed64 cooldown = state.Cooldown ?? -Fixed64.One;
        RecordValues.Look(chronicler, ref cooldown, "JumpCooldownTimer", -Fixed64.Two);
        RecordValues.Look(chronicler, ref state.HoldDuration, "JumpHoldDuration", -Fixed64.One);
        RecordChronicleTime.Look(chronicler, ref state.Start, "JumpStartTime");
        RecordValues.Look(chronicler, ref state.Direction, "FrameJumpDirection", -Vector2d.Forward);
        // A missing speed must fail even when zero is legal. Only the launch axis can supply its sign.
        Fixed64 invalidSpeed = state.Direction.X < Fixed64.Zero ? Fixed64.One : -Fixed64.One;
        RecordValues.Look(chronicler, ref state.Horizontal, "JumpHorizontalSpeed", invalidSpeed);
        state.Cooldown = cooldown == -Fixed64.One ? null : cooldown;
        // Timing belongs to the launch. A newly installed profile may have different limits.
        bool directed = state.Direction != Vector2d.Zero;
        bool held = state.HoldDuration > Fixed64.Zero;
        ChronicleGuard.ThrowIfTrue((state.Cooldown.GetValueOrDefault() < Fixed64.Zero)
            | state.HoldDuration < Fixed64.Zero | state.Start > _context.ElapsedTime
            | (held != (state.Start != default)) | (held & (!directed | vertical <= Fixed64.Zero))
            | (directed & (count <= 0 | state.Direction.Y <= Fixed64.Zero | !state.Direction.IsNormalized()))
            | (state.Horizontal != Fixed64.Zero & state.Horizontal.Sign() != state.Direction.X.Sign()),
            message: "Serialized planar jump continuation is invalid.");
        return state;
    }

    private Vector2d RecordMove(IChronicler chronicler)
    {
        var move = Locomotion.Profile.Move;
        var expected = move == null
            ? (Fixed64.Zero, Fixed64.Zero, Fixed64.Zero, Fixed64.Zero, -Fixed64.One)
            : (move.MaxGroundAcceleration, move.MaxAirAcceleration, move.MaxGroundBraking,
                move.MaxAirBraking, move.MaxAirSpeed ?? -Fixed64.One);
        var (ground, air, groundBrake, airBrake, airSpeed) = expected;
        Vector2d velocity = Locomotion.MoveVelocity;
        // Zero rates denote instant response. An absent air cap and a zero air cap are distinct.
        RecordValues.Look(chronicler, ref ground, "MaxGroundAcceleration", -Fixed64.One);
        RecordValues.Look(chronicler, ref air, "MaxAirAcceleration", -Fixed64.One);
        RecordValues.Look(chronicler, ref groundBrake, "MaxGroundBraking", -Fixed64.One);
        RecordValues.Look(chronicler, ref airBrake, "MaxAirBraking", -Fixed64.One);
        RecordValues.Look(chronicler, ref airSpeed, "MaxAirSpeed", -Fixed64.Two);
        RecordValues.Look(chronicler, ref velocity, "MoveVelocity", new Vector2d(Fixed64.MaxValue, Fixed64.MaxValue));
        ChronicleGuard.ThrowIfTrue(!expected.Equals((ground, air, groundBrake, airBrake, airSpeed))
            | (move == null & velocity != Vector2d.Zero) | !velocity.TryGetMagnitudeCeiling(out _),
            message: "Serialized planar Move tuning or continuation is invalid.");
        return velocity;
    }

    private void RecordShell(IChronicler chronicler, bool loading)
    {
        string? kind = loading ? null : RecordKind;
        int schema = loading ? 0 : RecordSchemaVersion;
        var profile = Locomotion.Profile;
        var settings = profile.Settings;
        var (mode, capabilities, normal) = (Mode, _capabilities, _minimumSupportNormalDot);
        var (speed, turn, gravity, jump, jumps) = (settings.MoveSpeed, settings.TurnRateRadians, settings.Gravity,
            settings.JumpSpeed, settings.MaxJumpCount);
        Fixed64 terminalSpeed = profile.ControlledDescentTerminalSpeed;
        Fixed64 deceleration = profile.ControlledDescentDeceleration;
        Fixed64 control = profile.ControlledDescentControlMultiplier;
        RecordValues.Look(chronicler, ref kind, "Kind", null);
        RecordValues.Look(chronicler, ref schema, "SchemaVersion", 0);
        RecordValues.Look(chronicler, ref mode, "Mode", default);
        RecordValues.Look(chronicler, ref capabilities, "Capabilities", TraversalCapability.None);
        RecordValues.Look(chronicler, ref normal, "MinimumSupportNormalDot", Fixed64.Zero);
        RecordValues.Look(chronicler, ref speed, "MoveSpeed", Fixed64.Zero);
        RecordValues.Look(chronicler, ref turn, "TurnRateRadians", Fixed64.Zero);
        RecordValues.Look(chronicler, ref gravity, "Gravity", Fixed64.Zero);
        RecordValues.Look(chronicler, ref jump, "JumpSpeed", Fixed64.Zero);
        RecordValues.Look(chronicler, ref jumps, "MaxJumpCount", 0);
        RecordValues.Look(chronicler, ref terminalSpeed, "ControlledDescentTerminalSpeed", Fixed64.Zero);
        RecordValues.Look(chronicler, ref deceleration, "ControlledDescentDeceleration", Fixed64.Zero);
        // Zero is valid steering, so a missing field must decode outside the allowed range.
        RecordValues.Look(chronicler, ref control, "ControlledDescentControlMultiplier", -Fixed64.One);

        if (loading)
        {
            ChronicleGuard.ThrowIfTrue(kind != RecordKind | schema != RecordSchemaVersion,
                message: "Serialized NavMotor2D kind or schema is unsupported.");
            ChronicleGuard.ThrowIfTrue(!(mode, capabilities, normal).Equals((Mode, _capabilities, _minimumSupportNormalDot))
                | !(speed, turn, gravity, jump, jumps).Equals((settings.MoveSpeed, settings.TurnRateRadians,
                    settings.Gravity, settings.JumpSpeed, settings.MaxJumpCount))
                | terminalSpeed != profile.ControlledDescentTerminalSpeed | deceleration != profile.ControlledDescentDeceleration
                | control != profile.ControlledDescentControlMultiplier,
                message: "Serialized NavMotor2D must exactly match the configured mode, capabilities, and tuning.");
        }
    }
}
