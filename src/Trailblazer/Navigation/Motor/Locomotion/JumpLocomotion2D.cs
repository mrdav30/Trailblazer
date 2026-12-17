//=======================================================================
// JumpLocomotion2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using Chronicler.Timing;
using FixedMathSharp;
using Trailblazer.Support;

namespace Trailblazer.Navigation.Motor;

/// <summary>Configures side-view jump extension, cooldown, and launch direction.</summary>
/// <remarks>The profile's jump speed sets impulse magnitude. Its maximum jump count limits launches per airtime.</remarks>
public sealed class JumpLocomotion2D : Locomotion2D
{
    /// <summary>Gets the spatial defaults for hold height, cooldown, and walkable surface influence.</summary>
    public static JumpLocomotion2D Default => new(JumpLocomotion.DefaultExtraJumpHeight,
        JumpLocomotion.DefaultCooldownTime, JumpLocomotion.DefaultPerpendicularJumpAmount);

    internal JumpLocomotion2D() { }

    /// <summary>Gets whether this module uses directed impulses and hold input.</summary>
    public bool UsesImpulse { get; }

    internal JumpState2D State;

    /// <summary>Gets whether held input can extend the launch.</summary>
    public bool IsHoldingJump => State.HoldDuration > Fixed64.Zero;

    /// <summary>Gets whether launch admission is cooling down.</summary>
    public bool IsCoolingDown => State.Cooldown.HasValue;

    /// <summary>Gets the start of the active hold window.</summary>
    public ChronicleTimestamp JumpStartTime => State.Start;

    /// <summary>Gets the committed launch axis.</summary>
    public Vector2d FrameJumpDirection => State.Direction;

    /// <summary>Gets elapsed cooldown time or zero when idle.</summary>
    public Fixed64 CooldownTimer => State.Cooldown.GetValueOrDefault();

    [Transient]
    internal JumpState2D Continuation
    {
        get => State;
        private set
        {
            RequireMutable(ordinaryMotion: value.Direction != Vector2d.Zero);
            Motor?.ValidateJump(value, Motor.Locomotion.JumpCount, Motor.Locomotion.VerticalVelocity);
            RequireCompatible(value, IsEnabled);
            State = value;
        }
    }

    internal void Retune(JumpLocomotion2D? previous) =>
        State = IsEnabled && UsesImpulse ? previous?.State ?? default : default;

    internal void StartCooldown()
    {
        if (IsEnabled && CooldownTime > Fixed64.Zero)
            State.Cooldown = Fixed64.Zero;
    }

    internal void Restore(JumpLocomotion2D loaded)
    {
        RestoreEnablement(loaded);
        State = loaded.State;
    }

    internal override void ClearState() => State = default;

    internal JumpLocomotion2D CreateForActor() => UsesImpulse
        ? new JumpLocomotion2D(ExtraJumpHeight, CooldownTime, PerpendicularJumpAmount) { IsEnabled = IsEnabled }
        : new JumpLocomotion2D { IsEnabled = IsEnabled };

    /// <summary>Creates side-view jump tuning.</summary>
    /// <param name="extraJumpHeight">Nonnegative extension distance. Dividing by jump speed gives the hold window.</param>
    /// <param name="cooldownTime">Nonnegative cooldown duration in seconds.</param>
    /// <param name="perpendicularJumpAmount">Fraction of the angle from upright to the walkable normal, from zero to one.</param>
    public JumpLocomotion2D(Fixed64 extraJumpHeight, Fixed64 cooldownTime, Fixed64 perpendicularJumpAmount)
    {
        ChronicleGuard.ThrowIfArgument(extraJumpHeight < Fixed64.Zero, nameof(extraJumpHeight));
        ChronicleGuard.ThrowIfArgument(cooldownTime < Fixed64.Zero, nameof(cooldownTime));
        ChronicleGuard.ThrowIfArgument(perpendicularJumpAmount < Fixed64.Zero || perpendicularJumpAmount > Fixed64.One,
            nameof(perpendicularJumpAmount));
        UsesImpulse = true;
        ExtraJumpHeight = extraJumpHeight;
        CooldownTime = cooldownTime;
        PerpendicularJumpAmount = perpendicularJumpAmount;
    }

    /// <summary>Gets the height used to bound the held-input window.</summary>
    public Fixed64 ExtraJumpHeight { get; }

    /// <summary>Gets the cooldown duration in seconds.</summary>
    public Fixed64 CooldownTime { get; }

    /// <summary>Gets the angular influence of the launch surface normal.</summary>
    public Fixed64 PerpendicularJumpAmount { get; }

    private protected override void RecordState(IChronicler chronicler, bool enabled)
    {
        // An all-zero impulse is distinct from the settings-only arc.
        var expected = UsesImpulse
            ? (ExtraJumpHeight, CooldownTime, PerpendicularJumpAmount)
            : (-Fixed64.One, -Fixed64.One, -Fixed64.One);
        var (height, duration, influence) = expected;
        RecordValues.Look(chronicler, ref height, "ExtraJumpHeight", -Fixed64.Two);
        RecordValues.Look(chronicler, ref duration, "CooldownTime", -Fixed64.Two);
        RecordValues.Look(chronicler, ref influence, "PerpendicularJumpAmount", -Fixed64.Two);
        ChronicleGuard.ThrowIfTrue(!expected.Equals((height, duration, influence)),
            message: "Serialized planar Jump tuning must match the installed profile.");
        var state = State;
        Fixed64 cooldown = state.Cooldown ?? -Fixed64.One;
        RecordValues.Look(chronicler, ref cooldown, "JumpCooldownTimer", -Fixed64.Two);
        RecordValues.Look(chronicler, ref state.HoldDuration, "JumpHoldDuration", -Fixed64.One);
        RecordChronicleTime.Look(chronicler, ref state.Start, "JumpStartTime");
        RecordValues.Look(chronicler, ref state.Direction, "FrameJumpDirection", -Vector2d.Forward);
        // A missing speed must fail even when zero is legal. Only the launch axis can supply its sign.
        Fixed64 invalidSpeed = state.Direction.X < Fixed64.Zero ? Fixed64.One : -Fixed64.One;
        RecordValues.Look(chronicler, ref state.Horizontal, "JumpHorizontalSpeed", invalidSpeed);
        state.Cooldown = cooldown == -Fixed64.One ? null : cooldown;
        RequireCompatible(state, enabled);
        if (chronicler.Mode == SerializationMode.Loading)
            State = state;
    }

    private void RequireCompatible(JumpState2D state, bool enabled)
    {
        // Timing belongs to the launch. A newly installed profile may have different limits.
        bool directed = state.Direction != Vector2d.Zero;
        bool held = state.HoldDuration > Fixed64.Zero;
        ChronicleGuard.ThrowIfTrue((state.Cooldown.GetValueOrDefault() < Fixed64.Zero)
            | state.HoldDuration < Fixed64.Zero | state.Start < default(ChronicleTimestamp)
            | (held != (state.Start != default)) | (held & state.Direction.Y <= Fixed64.Zero)
            | (directed & (state.Direction.Y < Fixed64.Zero | !state.Direction.IsNormalized()))
            | ((!enabled | !UsesImpulse) & (held | directed | state.Cooldown.HasValue))
            | (state.Horizontal != Fixed64.Zero & state.Horizontal.Sign() != state.Direction.X.Sign()),
            message: "Serialized planar jump continuation is invalid.");
    }
}
