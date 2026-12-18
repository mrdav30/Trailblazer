//=======================================================================
// JumpLocomotion.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using Chronicler;
using Chronicler.Timing;
using FixedMathSharp;
using Trailblazer.Support;

namespace Trailblazer.Navigation.Motor;

/// <summary>
/// Handles the scout’s jumping mechanics, including jump height, cooldown, and movement control while airborne.
/// </summary>
/// <remarks>
/// This locomotion component determines how high the scout can jump, how much control they retain mid-air,
/// and enforces a cooldown period between consecutive jumps.
/// </remarks>
public class JumpLocomotion : LocomotionModule
{
    private TrailblazerWorldContext? _context;

    #region Constants

    /// <summary>
    /// The default base jump height, representing how high the scout jumps when pressing and immediately releasing the jump button.
    /// </summary>
    public static readonly Fixed64 DefaultBaseJumpHeight = Fixed64.One;

    /// <summary>
    /// The additional height added when the jump button is held longer.
    /// </summary>
    public static readonly Fixed64 DefaultExtraJumpHeight = (Fixed64)2f;

    /// <summary>
    /// Determines how much the scout's jump direction is influenced by the slope of the surface they are on.
    /// </summary>
    public static readonly Fixed64 DefaultPerpendicularJumpAmount = Fixed64.Half;

    /// <summary>
    /// Determines how much the scout's jump direction is influenced by steep slopes.
    /// </summary>
    public static readonly Fixed64 DefaultSteepPerpendicularJumpAmount = Fixed64.Half;

    /// <summary>
    /// Determines how much movement input affects the scout while jumping.
    /// </summary>
    public static readonly Fixed64 DefaultJumpControlMultiplier = Fixed64.FromFraction(3, 8); // 75% control when jumping

    /// <summary>
    /// The default cooldown time after a jump before the scout can jump again.
    /// </summary>
    public static readonly Fixed64 DefaultCooldownTime = Fixed64.FromFraction(1, 5);

    /// <summary>
    /// The default duration after jumping during which ground checks should be ignored.
    /// </summary>
    public static readonly Fixed64 DefaultAvoidGroundingTimer = Fixed64.FromFraction(1, 20);

    #endregion

    #region Configuration State

    /// <summary>
    /// Maximum number of consecutive jumps allowed (e.g., 2 = double jump).
    /// </summary>
    public int MaxJumpCount = 1;

    /// <summary>
    /// The cooldown time before another jump can be performed.
    /// </summary>
    public Fixed64 CooldownTime = DefaultCooldownTime;

    /// <summary>
    /// The duration after jumping where ground detection is temporarily disabled.
    /// </summary>
    public Fixed64 AvoidGroundingTimer = DefaultAvoidGroundingTimer;

    /// <summary>
    /// The base height the scout can jump when the button is pressed briefly.
    /// </summary>
    public Fixed64 BaseJumpHeight = DefaultBaseJumpHeight;

    /// <summary>
    /// Additional height gained when holding the jump button.
    /// </summary>
    public Fixed64 ExtraJumpHeight = DefaultExtraJumpHeight;

    /// <summary>
    /// Controls how much movement input affects the scout while jumping.
    /// Lower values reduce movement responsiveness.
    /// </summary>
    public Fixed64 JumpControlMultiplier = DefaultJumpControlMultiplier;

    /// <summary>
    /// Controls how much the scout jumps out perpendicular to the surface on walkable terrain.
    /// A value of 0 means fully vertical, and 1 means fully perpendicular.
    /// </summary>
    public Fixed64 PerpendicularJumpAmount = DefaultPerpendicularJumpAmount;

    /// <summary>
    /// Controls how much the scout jumps out perpendicular to the surface on steep terrain.
    /// A value of 0 means fully vertical, and 1 means fully perpendicular.
    /// </summary>
    public Fixed64 SteepPerpendicularJumpAmount = DefaultSteepPerpendicularJumpAmount;

    #endregion

    #region Transient State

    /// <summary>
    /// Indicates whether the scout is currently performing a jump.
    /// </summary>
    /// <remarks>
    /// This is true if the jump button was pressed and the scout is not grounded.
    /// </remarks>
    [Transient]
    public bool IsJumping { get; set; }

    /// <summary>
    /// Whether the current jump has a hold window that has not ended or been released.
    /// Only an accepted launch opens a new window.
    /// </summary>
    [Transient]
    public bool IsHoldingJump { get; set; }

    /// <summary>
    /// The elapsed simulation timestamp when the scout started jumping, in the owning clock lifetime.
    /// </summary>
    [Transient]
    public ChronicleTimestamp JumpStartTime { get; set; }

    /// <summary>
    /// The direction in which the scout jumped during the current frame.
    /// </summary>
    [Transient]
    public Vector3d FrameJumpDirection { get; set; }

    /// <summary>
    /// The elapsed time in the cooldown state.
    /// </summary>
    [Transient]
    public Fixed64 CooldownTimer { get; private set; }

    /// <summary>
    /// Indicates whether the scout is currently in a jump cooldown period.
    /// </summary>
    [Transient]
    public bool IsCoolingDown { get; private set; }

    /// <summary>
    /// The current number of jumps performed since the last grounding.
    /// </summary>
    public int JumpCount => Allowance.Count;

    // An isolated module can be recorded on its own. Installed modules always use the actor's count.
    private JumpAllowance _standalone;
    private ref JumpAllowance Allowance => ref (Owner == null ? ref _standalone : ref Owner.Jumps);

    [Transient]
    internal Fixed64 HoldDuration { get; private set; }

    internal bool HasLoadedRecord { get; private set; }

    private protected override void SetEnabled(bool enabled)
    {
        RequireClosedSpatialTraversal();
        base.SetEnabled(enabled);
    }

    internal void Retune(JumpLocomotion previous)
    {
        IsJumping = previous.IsJumping;
        IsHoldingJump = previous.IsHoldingJump;
        JumpStartTime = previous.JumpStartTime;
        HoldDuration = previous.HoldDuration;
        FrameJumpDirection = previous.FrameJumpDirection;
        CooldownTimer = previous.CooldownTimer;
        IsCoolingDown = previous.IsCoolingDown;
    }

    /// <summary>
    /// Returns true when the count and cooldown permit a new jump.
    /// This does not control the held-input extension of an already admitted jump.
    /// </summary>
    public bool CanJump => HasRemainingLaunch && !IsCoolingDown;

    internal bool HasRemainingLaunch => Allowance.HasRemaining(MaxJumpCount);

    private TrailblazerWorldContext RequireContext() =>
        _context ?? throw new InvalidOperationException("JumpLocomotion requires an explicit TrailblazerWorldContext.");

    private Fixed64 DeltaTime => RequireContext().DeltaTime;

    private ChronicleTimestamp ElapsedTime => RequireContext().ElapsedTime;

    #endregion

    #region Methods

    /// <summary>
    /// Records an accepted launch and captures its hold window using the current gravity.
    /// </summary>
    public void RegisterJump()
    {
        var gravity = Owner?.Forces.GravityForce ?? RequireContext().Forces.GravityForce;
        RegisterJump(GetHoldDuration(LaunchSpeed(gravity)));
    }

    internal Fixed64 LaunchSpeed(Fixed64 gravity) => FixedMath.Sqrt(2 * BaseJumpHeight * gravity);

    internal Fixed64 GetHoldDuration(Fixed64 speed) =>
        speed > Fixed64.Zero && ExtraJumpHeight > Fixed64.Zero ? ExtraJumpHeight / speed : Fixed64.Zero;

    internal void RegisterJump(Fixed64 duration)
    {
        ChronicleTimestamp startTime = ElapsedTime;
        bool exhausted = Allowance.RegisterLaunch(MaxJumpCount);
        IsJumping = true;
        HoldDuration = duration;
        IsHoldingJump = duration > Fixed64.Zero;
        JumpStartTime = startTime;

        // Start cooldown only if this was the last allowed jump
        if (exhausted)
            StartCooldown();
    }

    /// <summary>
    /// Starts the jump cooldown period, preventing another jump until the cooldown expires.
    /// </summary>
    public void StartCooldown()
    {
        IsCoolingDown = CooldownTime > Fixed64.Zero;
        CooldownTimer = Fixed64.Zero;
    }

    /// <summary>
    /// Updates the jump cooldown timer, resetting the jump state when the cooldown expires.
    /// </summary>
    public void UpdateCooldown()
    {
        if (!IsCoolingDown)
            return;
        SetCooldown(JumpTiming.AdvanceCooldown(CooldownTimer, DeltaTime, CooldownTime));
    }

    internal void SetCooldown(Fixed64? elapsed)
    {
        CooldownTimer = elapsed.GetValueOrDefault();
        IsCoolingDown = elapsed.HasValue;
    }

    /// <summary>
    /// Resets jump state upon grounding.
    /// </summary>
    public void ResetJumpCounter()
    {
        Allowance.Reset();
        IsJumping = false;
        IsHoldingJump = false;
    }

    internal override void Detach()
    {
        base.Detach();
        _standalone.Reset();
        _context = null;
    }

    internal void BindContext(TrailblazerWorldContext context)
    {
        TrailblazerWorldContext.ThrowIfUnusable(context);
        _context = context;
    }

    #endregion

    /// <inheritdoc />
    public override void RecordData(IChronicler chronicler)
    {
        if (chronicler.Mode == SerializationMode.Loading)
            RequireClosedSpatialTraversal();
        int schemaVersion = 2;
        RecordValues.Look(chronicler, ref schemaVersion, "SchemaVersion", 0);
        ChronicleGuard.ThrowIfTrue(
            chronicler.Mode == SerializationMode.Loading && schemaVersion != 2,
            message: "Serialized jump schema is missing, retired, or unsupported.");
        // Validate the complete timing record before changing any live configuration.
        ChronicleTimestamp jumpStartTime = JumpStartTime;
        RecordChronicleTime.Look(chronicler, ref jumpStartTime, "JumpStartTime");
        Fixed64 duration = HoldDuration;
        RecordValues.Look(chronicler, ref duration, "JumpHoldDuration", -Fixed64.One);
        int spent = _standalone.Count;
        if (Owner == null)
            RecordValues.Look(chronicler, ref spent, "JumpCount", -1);
        ChronicleGuard.ThrowIfTrue(duration < Fixed64.Zero | spent < 0, message: "Invalid jump continuation.");

        RecordValues.Look(chronicler, ref _isEnabled, "IsEnabled", true);
        RecordValues.Look(chronicler, ref MaxJumpCount, "MaxJumpCount", 1);
        RecordValues.Look(chronicler, ref CooldownTime, "CooldownTime", DefaultCooldownTime);
        RecordValues.Look(chronicler, ref AvoidGroundingTimer, "AvoidGroundingTimer", DefaultAvoidGroundingTimer);
        RecordValues.Look(chronicler, ref BaseJumpHeight, "BaseJumpHeight", DefaultBaseJumpHeight);
        RecordValues.Look(chronicler, ref ExtraJumpHeight, "ExtraJumpHeight", DefaultExtraJumpHeight);
        RecordValues.Look(chronicler, ref JumpControlMultiplier, "JumpControlMultiplier", DefaultJumpControlMultiplier);
        RecordValues.Look(chronicler, ref PerpendicularJumpAmount, "PerpendicularJumpAmount", DefaultPerpendicularJumpAmount);
        RecordValues.Look(chronicler, ref SteepPerpendicularJumpAmount, "SteepPerpendicularJumpAmount", DefaultSteepPerpendicularJumpAmount);

        bool isJumping = IsJumping;
        bool isHoldingJump = IsHoldingJump;
        Vector3d frameJumpDirection = FrameJumpDirection;
        Fixed64 cooldownTimer = CooldownTimer;
        bool isCoolingDown = IsCoolingDown;

        RecordValues.Look(chronicler, ref isJumping, "IsJumping", false);
        RecordValues.Look(chronicler, ref isHoldingJump, "IsHoldingJump", false);
        RecordValues.Look(chronicler, ref frameJumpDirection, "FrameJumpDirection", Vector3d.Zero);
        RecordValues.Look(chronicler, ref cooldownTimer, "CooldownTimer", Fixed64.Zero);
        RecordValues.Look(chronicler, ref isCoolingDown, "IsCoolingDown", false);

        if (chronicler.Mode == SerializationMode.Loading)
        {
            IsJumping = isJumping;
            IsHoldingJump = isHoldingJump;
            JumpStartTime = jumpStartTime;
            FrameJumpDirection = frameJumpDirection;
            CooldownTimer = cooldownTimer;
            IsCoolingDown = isCoolingDown;
            HoldDuration = duration;
            _standalone.Count = spent;
            HasLoadedRecord = true;

            if (!_isEnabled)
                this.ClearTransientState();
        }
    }
}
