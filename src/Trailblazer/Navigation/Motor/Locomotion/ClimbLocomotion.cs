//=======================================================================
// ClimbLocomotion.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;
using Trailblazer.Support;

namespace Trailblazer.Navigation.Motor;

/// <summary>
/// Stores climb locomotion configuration and runtime attachment state.
/// </summary>
public class ClimbLocomotion : LocomotionModule
{
    /// <summary>
    /// Default maximum speed while climbing.
    /// </summary>
    public static readonly Fixed64 DefaultMaxClimbSpeed = Fixed64.One;

    /// <summary>
    /// Default maximum acceleration while climbing.
    /// </summary>
    public static readonly Fixed64 DefaultMaxClimbAcceleration = (Fixed64)8;

    /// <summary>
    /// Default gravity compensation applied while attached to a climb affordance.
    /// </summary>
    public static readonly Fixed64 DefaultGravityCompensationWhileClimbing = Fixed64.One;

    /// <summary>
    /// Default positional tolerance used when validating attachment continuity without a stable affordance id.
    /// </summary>
    public static readonly Fixed64 DefaultClimbStartTolerance = Fixed64.Half;

    /// <summary>
    /// Determines whether this locomotion may engage with climb affordances.
    /// </summary>
    public bool CanClimb = true;

    /// <summary>
    /// Maximum climb speed while attached.
    /// </summary>
    public Fixed64 MaxClimbSpeed = DefaultMaxClimbSpeed;

    /// <summary>
    /// Maximum acceleration while attached.
    /// </summary>
    public Fixed64 MaxClimbAcceleration = DefaultMaxClimbAcceleration;

    /// <summary>
    /// Fraction of gravity canceled on ordinary climbs. A cleared mantle follows its directed step.
    /// </summary>
    public Fixed64 GravityCompensationWhileClimbing = DefaultGravityCompensationWhileClimbing;

    /// <summary>
    /// Extra reach for anonymous grip continuity. The host decides initial reach.
    /// </summary>
    public Fixed64 ClimbStartTolerance = DefaultClimbStartTolerance;

    /// <summary>
    /// Whether lateral traverse across a climb surface is allowed.
    /// </summary>
    public bool AllowLateralTraverse = true;

    /// <summary>
    /// Require the resolver to implement IActiveMantleValidator and approve each proposed mantle step.
    /// </summary>
    public bool ValidateActiveMantleWithHost;

    /// <summary>
    /// Optional host-owned resolver that supplies deterministic climb affordance snapshots.
    /// </summary>
    public IClimbAffordanceResolver? ClimbResolver;

    /// <summary>
    /// Whether active climb movement is currently attached to an affordance.
    /// </summary>
    [Transient]
    public bool IsClimbing { get; set; }

    /// <summary>
    /// Whether the locomotion is currently in a mantle/top-out phase.
    /// </summary>
    [Transient]
    public bool IsMantling { get; set; }

    /// <summary>
    /// Kind of affordance currently attached, when active.
    /// </summary>
    [Transient]
    public ClimbAffordanceKind ActiveClimbKind { get; set; }

    /// <summary>
    /// Stable host affordance identity when available.
    /// </summary>
    [Transient]
    public int? AttachmentId { get; set; }

    /// <summary>Host generation of the committed grip.</summary>
    [Transient]
    public long Lifetime { get; set; }

    /// <summary>
    /// Stored attachment point for the current climb interaction.
    /// </summary>
    [Transient]
    public Vector3d AttachmentPoint { get; set; }

    /// <summary>
    /// Stored attachment surface normal for the current climb interaction.
    /// </summary>
    [Transient]
    public Vector3d AttachedSurfaceNormal { get; set; }

    /// <summary>
    /// Stored climb up direction for the current climb interaction.
    /// </summary>
    [Transient]
    public Vector3d AttachedUpDirection { get; set; }

    /// <summary>
    /// Whether lateral movement is allowed for the active frame snapshot.
    /// </summary>
    [Transient]
    public bool ActiveAllowLateralTraverse { get; set; }

    /// <summary>
    /// Whether descent is allowed for the active frame snapshot.
    /// </summary>
    [Transient]
    public bool ActiveAllowDescent { get; set; }

    /// <summary>
    /// Whether detaching via jump is allowed for the active frame snapshot.
    /// </summary>
    [Transient]
    public bool ActiveAllowDetachJump { get; set; }

    /// <summary>
    /// Whether mantling is allowed for the active frame snapshot.
    /// </summary>
    [Transient]
    public bool ActiveAllowMantle { get; set; }

    /// <summary>
    /// Current mantle target when a ledge affordance supplies one.
    /// </summary>
    [Transient]
    public Vector3d? MantleTargetPosition { get; set; }

    /// <summary>
    /// Applies a climb affordance snapshot to update the active attachment state for the current frame.
    /// </summary>
    /// <param name="snapshot"></param>
    public void ApplyClimbSnapshot(ClimbAffordanceSnapshot snapshot)
    {
        ActiveClimbKind = snapshot.Kind;
        AttachmentId = snapshot.AffordanceId;
        Lifetime = snapshot.Lifetime;
        AttachmentPoint = snapshot.AttachmentPoint;
        AttachedSurfaceNormal = snapshot.SurfaceNormal;
        AttachedUpDirection = snapshot.UpDirection;
        ActiveAllowLateralTraverse = snapshot.AllowLateralTraverse && AllowLateralTraverse;
        ActiveAllowDescent = snapshot.AllowDescent;
        ActiveAllowDetachJump = snapshot.AllowDetachJump;
        ActiveAllowMantle = snapshot.AllowMantle && snapshot.MantleTargetPosition.HasValue;
        MantleTargetPosition = snapshot.MantleTargetPosition;
    }

    /// <summary>
    /// Describes the committed grip. Without an exit, the target falls back to the attachment point.
    /// Use the snapshot supplied to <see cref="IActiveMantleValidator"/> for the proposed step.
    /// </summary>
    public ActiveMantleState CreateActiveMantleState()
    {
        return new ActiveMantleState(
            ActiveClimbKind,
            AttachmentId,
            AttachmentPoint,
            AttachedSurfaceNormal,
            AttachedUpDirection,
            MantleTargetPosition ?? AttachmentPoint,
            Lifetime);
    }

    /// <inheritdoc />
    internal bool HasLoadedRecord { get; private set; }

    internal void Retune(ClimbLocomotion previous)
    {
        IsClimbing = true;
        IsMantling = previous.IsMantling;
        ApplyClimbSnapshot(new ClimbAffordanceSnapshot(previous.ActiveClimbKind, previous.AttachmentPoint,
            previous.AttachedSurfaceNormal, previous.AttachedUpDirection, previous.AttachmentId,
            allowLateralTraverse: previous.ActiveAllowLateralTraverse, allowDescent: previous.ActiveAllowDescent,
            allowMantle: previous.ActiveAllowMantle, allowDetachJump: previous.ActiveAllowDetachJump,
            mantleTargetPosition: previous.MantleTargetPosition, lifetime: previous.Lifetime));
    }

    /// <inheritdoc/>
    public override void RecordData(IChronicler chronicler)
    {
        if (chronicler.Mode == SerializationMode.Loading)
            RequireSpatialLoad();
        long lifetime = Lifetime;
        RecordValues.Look(chronicler, ref lifetime, "Lifetime", -1L);
        ChronicleGuard.ThrowIfTrue(lifetime < 0, message: "Missing or invalid climb lifetime.");
        var enabled = _isEnabled;
        var canClimb = CanClimb;
        var maxClimbSpeed = MaxClimbSpeed;
        var maxClimbAcceleration = MaxClimbAcceleration;
        var gravityCompensationWhileClimbing = GravityCompensationWhileClimbing;
        var climbStartTolerance = ClimbStartTolerance;
        var allowLateralTraverse = AllowLateralTraverse;
        // An omitted false value is indistinguishable from losing the veto or unpinning an active exit.
        bool? validateActiveMantleWithHost = ValidateActiveMantleWithHost;
        RecordValues.Look(chronicler, ref enabled, "IsEnabled", true);
        RecordValues.Look(chronicler, ref canClimb, "CanClimb", true);
        RecordValues.Look(chronicler, ref maxClimbSpeed, "MaxClimbSpeed", DefaultMaxClimbSpeed);
        RecordValues.Look(chronicler, ref maxClimbAcceleration, "MaxClimbAcceleration", DefaultMaxClimbAcceleration);
        RecordValues.Look(chronicler, ref gravityCompensationWhileClimbing, "GravityCompensationWhileClimbing", DefaultGravityCompensationWhileClimbing);
        RecordValues.Look(chronicler, ref climbStartTolerance, "ClimbStartTolerance", DefaultClimbStartTolerance);
        RecordValues.Look(chronicler, ref allowLateralTraverse, "AllowLateralTraverse", true);
        RecordValues.Look(chronicler, ref validateActiveMantleWithHost, "ValidateActiveMantleWithHost", null);

        bool isClimbing = IsClimbing;
        bool? isMantling = IsMantling;
        ClimbAffordanceKind activeClimbKind = ActiveClimbKind;
        int? attachmentId = AttachmentId;
        Vector3d attachmentPoint = AttachmentPoint;
        Vector3d attachedSurfaceNormal = AttachedSurfaceNormal;
        Vector3d attachedUpDirection = AttachedUpDirection;
        bool activeAllowLateralTraverse = ActiveAllowLateralTraverse;
        bool activeAllowDescent = ActiveAllowDescent;
        bool activeAllowDetachJump = ActiveAllowDetachJump;
        bool activeAllowMantle = ActiveAllowMantle;
        Vector3d? mantleTargetPosition = MantleTargetPosition;

        RecordValues.Look(chronicler, ref isClimbing, "IsClimbing", false);
        RecordValues.Look(chronicler, ref isMantling, "IsMantling", null);
        RecordValues.Look(chronicler, ref activeClimbKind, "ActiveClimbKind", ClimbAffordanceKind.None);
        RecordValues.Look(chronicler, ref attachmentId, "AttachmentId", null);
        RecordValues.Look(chronicler, ref attachmentPoint, "AttachmentPoint", Vector3d.Zero);
        RecordValues.Look(chronicler, ref attachedSurfaceNormal, "AttachedSurfaceNormal", Vector3d.Zero);
        RecordValues.Look(chronicler, ref attachedUpDirection, "AttachedUpDirection", Vector3d.Zero);
        RecordValues.Look(chronicler, ref activeAllowLateralTraverse, "ActiveAllowLateralTraverse", false);
        RecordValues.Look(chronicler, ref activeAllowDescent, "ActiveAllowDescent", true);
        RecordValues.Look(chronicler, ref activeAllowDetachJump, "ActiveAllowDetachJump", true);
        RecordValues.Look(chronicler, ref activeAllowMantle, "ActiveAllowMantle", false);
        RecordValues.Look(chronicler, ref mantleTargetPosition, "MantleTargetPosition", null);

        if (chronicler.Mode == SerializationMode.Loading)
        {
            ChronicleGuard.ThrowIfTrue(!validateActiveMantleWithHost.HasValue | !isMantling.HasValue,
                message: "Missing mantle validation policy or continuation state.");
            ChronicleGuard.ThrowIfTrue(isMantling.GetValueOrDefault() & (!isClimbing | activeClimbKind != ClimbAffordanceKind.Ledge
                | !activeAllowMantle | !mantleTargetPosition.HasValue), message: "A mantle requires a held ledge and a cleared exit.");
            HasLoadedRecord = true;
            _isEnabled = enabled;
            CanClimb = canClimb;
            MaxClimbSpeed = maxClimbSpeed;
            MaxClimbAcceleration = maxClimbAcceleration;
            GravityCompensationWhileClimbing = gravityCompensationWhileClimbing;
            ClimbStartTolerance = climbStartTolerance;
            AllowLateralTraverse = allowLateralTraverse;
            ValidateActiveMantleWithHost = validateActiveMantleWithHost.GetValueOrDefault();
            Lifetime = lifetime;
            IsClimbing = isClimbing;
            IsMantling = isMantling.GetValueOrDefault();
            ActiveClimbKind = activeClimbKind;
            AttachmentId = attachmentId;
            AttachmentPoint = attachmentPoint;
            AttachedSurfaceNormal = attachedSurfaceNormal;
            AttachedUpDirection = attachedUpDirection;
            ActiveAllowLateralTraverse = activeAllowLateralTraverse;
            ActiveAllowDescent = activeAllowDescent;
            ActiveAllowDetachJump = activeAllowDetachJump;
            ActiveAllowMantle = activeAllowMantle;
            MantleTargetPosition = mantleTargetPosition;

            if (!_isEnabled)
                this.ClearTransientState();
        }
    }
}
