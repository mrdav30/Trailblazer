//=======================================================================
// PlatformLocomotion.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using Chronicler;
using FixedMathSharp;
using Trailblazer.Support;

namespace Trailblazer.Navigation.Motor;

/// <summary>
/// Tracks moving-platform attachment and departure-velocity transfer for a scout.
/// </summary>
/// <remarks>
/// Attached carry uses transform-derived displacement and rotation. Departure transfer uses
/// velocity sampled at the scout's local attachment point, not a physical force or impulse.
/// </remarks>
public class PlatformLocomotion : LocomotionModule
{
    private TrailblazerWorldContext? _context;
    private PlatformSnapshot? _activePlatform;
    private Vector3d _scoutLocalPoint;

    #region Constants

    /// <summary>
    /// Default height adjustment applied when standing on a moving platform.
    /// </summary>
    public static readonly Fixed64 DefaultHeightAdjust = Fixed64.FromRaw(0x80000000L); // 0.5f;

    /// <summary>
    /// Maximum number of frames the scout can remain attached to a platform before release.
    /// </summary>
    public const int MaxHoldPlatformFrames = 2;

    #endregion

    #region Configuration State

    /// <summary>
    /// The height offset applied when interacting with moving platforms.
    /// </summary>
    public Fixed64 HeightAdjust = DefaultHeightAdjust;

    #endregion

    #region Transient State

    internal override void ClearState()
    {
        _preservePreviousTransformForAttachment = false;
        base.ClearState();
    }

    /// <summary>
    /// Indicates whether the scout has just landed on a new platform.
    /// </summary>
    [Transient]
    public bool IsNewPlatform { get; set; }

    /// <summary>
    /// The currently active platform the scout is standing on, if any.
    /// </summary>
    [Transient]
    public PlatformSnapshot? ActivePlatform
    {
        get => _activePlatform;
        set
        {
            if (StationaryAttachmentPoint.HasValue
                && (value?.SupportsKinematicMotion != true
                    || value.Value.Id != _activePlatform!.Value.Id
                    || !value.Value.Transform.Equals(_activePlatform.Value.Transform)))
            {
                StationaryAttachmentPoint = null;
            }

            _activePlatform = value;
        }
    }

    /// <summary>
    /// The previously active platform, used for calculating platform velocity and movement transfer.
    /// This is cleared when the scout is not on a platform or when platform locomotion is disabled.
    ///
    /// </summary>
    [Transient]
    public PlatformSnapshot? PreviousPlatform { get; set; }

    /// <summary>
    /// A flag to preserve the previous platform's transform for attachment calculations,
    /// used when refreshing the same platform with a new transform.
    /// </summary>
    private bool _preservePreviousTransformForAttachment;

    /// <summary>
    /// The platform snapshot that the scout is currently holding onto, if any.
    /// </summary>
    [Transient]
    public PlatformSnapshot? HoldPlatform { get; set; }

    /// <summary>
    /// Selects departure-velocity transfer or extended attachment. Ordinary grounded carry
    /// also applies with <see cref="MotionTransfer.None"/>.
    /// </summary>
    [Transient]
    public MotionTransfer MovementTransfer { get; set; }

    /// <summary>
    /// The attachment point in platform-local coordinates, including <see cref="HeightAdjust"/>.
    /// </summary>
    [Transient]
    public Vector3d ScoutLocalPoint
    {
        get => _scoutLocalPoint;
        set
        {
            if (_scoutLocalPoint != value)
                StationaryAttachmentPoint = null;
            _scoutLocalPoint = value;
        }
    }

    [Transient]
    internal Vector3d? StationaryAttachmentPoint { get; set; }

    /// <summary>
    /// The local rotation of the scout relative to the platform.
    /// </summary>
    [Transient(typeof(FixedQuaternion), nameof(FixedQuaternion.Identity))]
    public FixedQuaternion ScoutLocalRotation { get; set; } = FixedQuaternion.Identity;

    /// <summary>
    /// The sampled world-space velocity of <see cref="ScoutLocalPoint"/>, in world units per second.
    /// </summary>
    /// <remarks>
    /// Includes motion of that attachment point due to platform translation and rotation.
    /// It is not necessarily the velocity of the platform's center.
    /// </remarks>
    [Transient]
    public Vector3d PlatformVelocity { get; set; }

    internal bool HasMotion => IsEnabled && (_activePlatform.HasValue || FramePlatformVelocity != Vector3d.Zero);

    /// <summary>
    /// Horizontal velocity retained after an accepted departure with <see cref="MotionTransfer.PermaTransfer"/>.
    /// </summary>
    /// <remarks>
    /// The motor adds this to airborne displacement independently of steering. Clipping can
    /// reduce either axis. Landing, a new jump or changing movement mode ends the transfer.
    /// </remarks>
    [Transient]
    public Vector3d FramePlatformVelocity
    {
        get => _transfer;
        set => _transfer = new Vector3d(value.X, Fixed64.Zero, value.Z);
    }

    private Vector3d _transfer;

    private TrailblazerWorldContext RequireContext() =>
        _context ?? throw new InvalidOperationException("PlatformLocomotion requires an explicit TrailblazerWorldContext.");

    private Fixed64 InvDeltaTime => RequireContext().InvDeltaTime;

    /// <summary>
    /// The number of frames the scout has been holding onto a platform.
    /// </summary>
    [Transient]
    public int HoldPlatformFrames { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the component is currently active and supports kinematic motion.
    /// </summary>
    public bool IsActive => IsEnabled && _activePlatform?.SupportsKinematicMotion == true;

    /// <summary>
    /// Gets whether extended platform attachment is selected by <see cref="MotionTransfer.PermaLocked"/>.
    /// The motor still checks platform eligibility and jump, flight, and climb state before carrying the scout.
    /// </summary>
    public bool IsLockedToPlatform => MovementTransfer == MotionTransfer.PermaLocked;

    /// <summary>
    /// Gets a value indicating whether the current object is holding a platform that supports kinematic motion.
    /// </summary>
    public bool IsHoldingPlatform => IsEnabled && HoldPlatform?.SupportsKinematicMotion == true;

    /// <summary>
    /// Gets whether the enabled module's transfer mode permits initial velocity transfer.
    /// </summary>
    /// <remarks>
    /// This is a configuration check, not a record that a transfer has already occurred.
    /// </remarks>
    public bool InertiaApplied => IsEnabled
        && (MovementTransfer == MotionTransfer.InitTransfer || MovementTransfer == MotionTransfer.PermaTransfer);

    #endregion

    #region Methods

    /// <summary>
    /// Samples the world-space velocity of the local attachment point over the fixed timestep.
    /// </summary>
    /// <remarks>
    /// Transforms the same <see cref="ScoutLocalPoint"/> through the current and previous platform
    /// snapshots, then divides its displacement by the context's timestep. A newly attached platform
    /// establishes snapshot history before sampling. Disabled modules do not update velocity;
    /// an enabled module without an active kinematic platform clears it.
    /// </remarks>
    public void UpdatePlatformVelocity()
    {
        SampleVelocity(default, hasPose: false);
        CommitSample();
    }

    internal Vector3d SampleVelocity(in TrekRequest request, bool hasPose = true)
    {
        if (!IsEnabled) return default;

        if (_activePlatform?.SupportsKinematicMotion != true)
        {
            PlatformVelocity = Vector3d.Zero;
            _preservePreviousTransformForAttachment = false;
            return default;
        }

        if (!AwaitingFirstPose)
        {
            // The first request supplies the rider pose that initial contact lacked.
            // Attach to the earlier snapshot before sampling a moving or turning deck.
            if (hasPose && IsNewPlatform)
            {
                _preservePreviousTransformForAttachment = true;
                HandlePlatformMovement(request.FootPosition ?? request.Origin, request.Rotation);
            }

            Vector3d currentPoint = _activePlatform.Value.Transform.TransformPoint(ScoutLocalPoint);
            Vector3d previousPoint = PreviousPlatform?.Transform.TransformPoint(ScoutLocalPoint) ?? Vector3d.Zero;

            // Sample attachment-point velocity for departure and landing transfer accounting.
            PlatformVelocity = (currentPoint - previousPoint) * InvDeltaTime;
            return currentPoint;
        }
        return default;
    }

    // A host can publish a new transform after attaching but before the first motor step.
    internal bool AwaitingFirstPose => IsNewPlatform
        && PreviousPlatform?.Transform.Equals(_activePlatform!.Value.Transform) != false;

    internal void CommitSample()
    {
        if (!IsActive) return;
        PreviousPlatform = ActivePlatform;
        IsNewPlatform = false;
        _preservePreviousTransformForAttachment = false;
    }

    internal override void Detach()
    {
        base.Detach();
        _context = null;
    }

    internal void BindContext(TrailblazerWorldContext context)
    {
        TrailblazerWorldContext.ThrowIfUnusable(context);
        _context = context;
    }

    /// <summary>
    /// Calculates the displacement and rotation delta for the stored platform attachment.
    /// </summary>
    /// <remarks>
    /// Returns motion deltas without changing the host's transform. The displacement is already
    /// in world units; do not multiply it by the timestep or add another platform-velocity displacement.
    /// When the carrier pose and accepted foot are unchanged, the positional delta is exactly zero.
    /// </remarks>
    /// <param name="position">The scout's world-space foot position, or origin when no foot snapshot is available.</param>
    /// <param name="rotation">The scout's current world rotation.</param>
    /// <param name="positionDelta">World-space displacement from the height-adjusted position to the platform attachment point.</param>
    /// <param name="rotationDelta">The platform attachment's rotation delta relative to the supplied rotation.</param>
    public void GetPlatformInfluence(
        Vector3d position,
        FixedQuaternion rotation,
        out Vector3d positionDelta,
        out FixedQuaternion rotationDelta)
    {
        var anchor = _activePlatform?.Transform.TransformPoint(ScoutLocalPoint) ?? Vector3d.Zero;
        ResolveInfluence(position, rotation, anchor, out positionDelta, out rotationDelta);
    }

    // The motor already transformed this point to sample the departure velocity.
    internal void ResolveInfluence(Vector3d position, FixedQuaternion rotation, Vector3d anchor,
        out Vector3d positionDelta, out FixedQuaternion rotationDelta)
    {
        // Navigator post-multiplies the delta. A target of identity can still require a turn.
        FixedQuaternion target = ActivePlatform?.Transform.Rotation * ScoutLocalRotation ?? rotation;
        rotationDelta = target == rotation ? FixedQuaternion.Identity : rotation.Inverse() * target;

        Vector3d newGlobalPoint = StationaryAttachmentPoint ?? anchor;
        position.Y += HeightAdjust;
        positionDelta = newGlobalPoint - position;
    }

    /// <summary>
    /// Assigns the scout to a sampled platform state, initiating a hold state.
    /// </summary>
    /// <param name="platform">The sampled platform snapshot to attach to.</param>
    public void SetHoldPlatform(PlatformSnapshot? platform)
    {
        HoldPlatform = NormalizeKinematicPlatform(platform);
        HoldPlatformFrames = 0;
    }

    /// <summary>
    /// Updates the platform hold state, releasing the hold if the hold duration expires.
    /// </summary>
    /// <returns>True if the scout should detach from the platform; otherwise, false.</returns>
    public bool TickHoldOnPlatform()
    {
        if (!IsHoldingPlatform)
            return false;

        HoldPlatformFrames++;
        if (HoldPlatformFrames >= MaxHoldPlatformFrames)
        {
            HoldPlatformFrames = 0;
            if (!ActivePlatform.HasValue || HoldPlatform!.Value != ActivePlatform.Value)
            {
                HoldPlatform = null;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Handles changes in the platform state based on the specified ground condition. Updates platform-related movement and state accordingly.
    /// </summary>
    /// <remarks>
    /// This method should be called whenever the underlying platform or ground condition changes,
    /// such as when stepping onto a new platform or leaving one.
    /// It resets and updates platform movement and transfer state as needed.
    /// </remarks>
    /// <param name="condition">The ground condition representing the current platform state. May be null if there is no platform contact.</param>
    public void HandlePlatformChange(GroundCondition? condition)
    {
        if (!IsEnabled)
            return;

        FramePlatformVelocity = default;
        _preservePreviousTransformForAttachment = false;
        if (condition?.Platform.SupportsKinematicMotion != true)
        {
            MovementTransfer = MotionTransfer.None;
            HoldPlatform = null;
            HoldPlatformFrames = 0;
            IsNewPlatform = false;
            _activePlatform = null;
            PreviousPlatform = null;
            StationaryAttachmentPoint = null;
            return;
        }

        var contact = condition.Value.Platform;
        MovementTransfer = condition.Value.MotionTransferState;
        if (_activePlatform?.Id != contact.Id)
        {
            // A replacement carrier has no history in common with the departed one.
            PreviousPlatform = contact;
            SetHoldPlatform(null);
            PlatformVelocity = default;
            IsNewPlatform = true;
            StationaryAttachmentPoint = null;
        }
        else if (!_activePlatform.Value.Transform.Equals(contact.Transform))
        {
            // Only CommitSample advances the attachment. A second refresh can
            // replace the target, but the foot still belongs to the original pose.
            PreviousPlatform ??= _activePlatform;
            // Drop the aborted sample's velocity when the deck moves again. An
            // unchanged first pose can still carry a host-supplied launch velocity.
            if (IsNewPlatform)
                PlatformVelocity = default;
            _preservePreviousTransformForAttachment = true;
            StationaryAttachmentPoint = null;
        }

        _activePlatform = contact;
    }

    private static PlatformSnapshot? NormalizeKinematicPlatform(PlatformSnapshot? platform) =>
        platform?.SupportsKinematicMotion == true ? platform : null;

    /// <summary>
    /// Updates the platform-local attachment point and rotation from the scout's accepted world pose.
    /// </summary>
    /// <remarks>
    /// Stores attachment state for subsequent platform carry; it does not move or rotate the host.
    /// </remarks>
    /// <param name="position">The accepted world-space foot position, or origin when no foot snapshot is available.</param>
    /// <param name="rotation">The accepted world rotation.</param>
    public void HandlePlatformMovement(Vector3d position, FixedQuaternion rotation)
    {
        position.Y += HeightAdjust;
        Fixed4x4 attachmentTransform = GetAttachmentTransform();
        ScoutLocalPoint = Fixed4x4.InverseTransformPoint(
            attachmentTransform,
            position);

        // The accepted point is exact only for the transform used to attach it.
        StationaryAttachmentPoint = !_preservePreviousTransformForAttachment && ActivePlatform?.SupportsKinematicMotion == true
            ? position
            : null;

        ScoutLocalRotation = attachmentTransform.Rotation.Inverse() * rotation;
    }

    private Fixed4x4 GetAttachmentTransform()
    {
        if (_preservePreviousTransformForAttachment)
            return PreviousPlatform!.Value.Transform;

        return ActivePlatform?.Transform ?? Fixed4x4.Identity;
    }

    #endregion

    /// <inheritdoc />
    public override void RecordData(IChronicler chronicler)
    {
        if (chronicler.Mode == SerializationMode.Loading)
            BeginModuleLoad();
        bool isEnabled = _isEnabled;
        Fixed64 heightAdjust = HeightAdjust;
        RecordValues.Look(chronicler, ref isEnabled, "IsEnabled", true);
        RecordValues.Look(chronicler, ref heightAdjust, "HeightAdjust", DefaultHeightAdjust);

        bool isNewPlatform = IsNewPlatform;
        PlatformSnapshot? activePlatform = ActivePlatform;
        PlatformSnapshot? previousPlatform = PreviousPlatform;
        PlatformSnapshot? holdPlatform = HoldPlatform;
        MotionTransfer movementTransfer = MovementTransfer;
        Vector3d scoutLocalPoint = ScoutLocalPoint;
        Vector3d? stationaryAttachmentPoint = StationaryAttachmentPoint;
        FixedQuaternion scoutLocalRotation = ScoutLocalRotation;
        Vector3d platformVelocity = PlatformVelocity;
        Vector3d? framePlatformVelocity = FramePlatformVelocity;
        int holdPlatformFrames = HoldPlatformFrames;

        RecordValues.Look(chronicler, ref isNewPlatform, "IsNewPlatform", false);
        RecordValues.Look(chronicler, ref activePlatform, "ActivePlatform", null);
        RecordValues.Look(chronicler, ref previousPlatform, "PreviousPlatform", null);
        RecordValues.Look(chronicler, ref holdPlatform, "HoldPlatform", null);
        RecordValues.Look(chronicler, ref movementTransfer, "MovementTransfer", MotionTransfer.None);
        RecordValues.Look(chronicler, ref scoutLocalPoint, "ScoutLocalPoint", Vector3d.Zero);
        RecordValues.Look(chronicler, ref stationaryAttachmentPoint, "StationaryAttachmentPoint", null);
        RecordValues.Look(chronicler, ref scoutLocalRotation, "ScoutLocalRotation", FixedQuaternion.Identity);
        RecordValues.Look(chronicler, ref platformVelocity, "PlatformVelocity", Vector3d.Zero);
        RecordValues.Look(chronicler, ref framePlatformVelocity, "FramePlatformVelocity", null);
        RecordValues.Look(chronicler, ref holdPlatformFrames, "HoldPlatformFrames", 0);

        if (chronicler.Mode == SerializationMode.Loading)
        {
            ChronicleGuard.ThrowIfTrue(!framePlatformVelocity.HasValue | framePlatformVelocity.GetValueOrDefault().Y != Fixed64.Zero,
                message: "Platform records require a horizontal transfer velocity.");
            if (stationaryAttachmentPoint.HasValue)
            {
                ChronicleGuard.ThrowIfTrue(
                    activePlatform?.SupportsKinematicMotion != true
                    || Fixed4x4.InverseTransformPoint(activePlatform.Value.Transform, stationaryAttachmentPoint.Value) != scoutLocalPoint,
                    message: "The stationary platform attachment must match the active carrier and local point.");
            }

            _isEnabled = isEnabled;
            HeightAdjust = heightAdjust;
            ActivePlatform = NormalizeKinematicPlatform(activePlatform);
            PreviousPlatform = NormalizeKinematicPlatform(previousPlatform);
            HoldPlatform = NormalizeKinematicPlatform(holdPlatform);
            IsNewPlatform = ActivePlatform?.SupportsKinematicMotion == true && isNewPlatform;
            MovementTransfer = ActivePlatform?.SupportsKinematicMotion == true
                ? movementTransfer
                : MotionTransfer.None;
            ScoutLocalPoint = scoutLocalPoint;
            StationaryAttachmentPoint = stationaryAttachmentPoint;
            ScoutLocalRotation = scoutLocalRotation;
            PlatformVelocity = ActivePlatform?.SupportsKinematicMotion == true
                ? platformVelocity
                : Vector3d.Zero;
            FramePlatformVelocity = framePlatformVelocity.GetValueOrDefault();
            HoldPlatformFrames = HoldPlatform?.SupportsKinematicMotion == true
                ? holdPlatformFrames
                : 0;
            _preservePreviousTransformForAttachment = false;

            if (!_isEnabled)
                this.ClearTransientState();
        }
    }
}
