//=======================================================================
// TrekRequest.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Runtime.CompilerServices;
using Chronicler;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>
/// Represents a movement request for <see cref="NavMotor"/>,
/// containing the current origin, foot position, rotation, direction, speed, and frame-owned locomotion intent.
/// </summary>
[Serializable]
public struct TrekRequest : IRecordable
{
    /// <summary>
    /// The world position from which the scout is requesting movement.
    /// </summary>
    public Vector3d Origin;

    /// <summary>
    /// The position of the scout's foot in world space, used for ground detection and platform interaction.
    /// </summary>
    public Vector3d? FootPosition;

    private FixedQuaternion _rotation;

    /// <summary>Gets or sets the requested world-space orientation.</summary>
    /// <value>The supplied orientation, or <see cref="FixedQuaternion.Identity"/> for an uninitialized request.</value>
    /// <exception cref="ArgumentException">The assigned orientation is zero.</exception>
    public FixedQuaternion Rotation
    {
        readonly get => TryGetRotation(out var rotation) ? rotation : FixedQuaternion.Identity;
        set
        {
            ValidateRotation(value, nameof(value));
            _rotation = EncodeRotation(value);
        }
    }

    // Identity is encoded as zero, so steering can skip both decoding and matrix inversion.
    internal readonly bool TryGetRotation(out FixedQuaternion rotation)
    {
        rotation = _rotation;
        return rotation != default;
    }

    /// <summary>
    /// Normalized distance of movement
    /// </summary>
    public Vector3d Direction;

    /// <summary>
    /// Optional world-space facing direction that overrides the default "face movement" behavior for this request.
    /// </summary>
    public Vector3d? FacingDirection;

    // Hosts can also populate the public field directly or through a saved frame.
    internal static bool HasExplicitFacing(in Vector3d? direction) =>
        direction.HasValue && direction.Value != Vector3d.Zero;

    /// <summary>
    /// The speed at which the scout wants to move.
    /// </summary>
    /// <remarks>Choose Fast for full swim or flight speed. Stationary suppresses voluntary steering.</remarks>
    public TrekSpeed Speed;

    /// <summary>Requests a new launch on this frame. Set once per press.</summary>
    public bool IsRequestingJump;

    /// <summary>Extends an accepted jump for this frame without requesting another launch.</summary>
    /// <remarks>Set both jump flags to extend the current jump while requesting another launch.</remarks>
    public bool IsHoldingJump;

    /// <summary>
    /// Per-frame host query result that authoritatively answers whether jump may spend host-owned resources this frame.
    /// </summary>
    public bool CanAffordJump;

    /// <summary>
    /// Indicates whether the scout is requesting controlled flight.
    /// </summary>
    public bool IsRequestingFlight;

    /// <summary>
    /// Indicates whether the scout is requesting fall-preserving controlled descent.
    /// </summary>
    public bool IsRequestingControlledDescent;

    /// <summary>
    /// Indicates whether the scout is requesting active swimming while traversing liquid.
    /// </summary>
    public bool IsRequestingSwim;

    /// <summary>
    /// Indicates whether the scout is requesting climb engagement or continuation.
    /// </summary>
    public bool IsRequestingClimb;

    /// <summary>
    /// Initializes a new instance of the TrekRequest class with default values.
    /// </summary>
    public TrekRequest()
    {
        CanAffordJump = true;
    }

    /// <summary>
    /// Sets the current movement request parameters, including direction, speed, and action flags such as jump, flight, swim, and climb.
    /// </summary>
    /// <param name="direction">The movement direction vector to apply for the request.</param>
    /// <param name="speed">The speed at which the movement should be performed.</param>
    /// <param name="isRequestingJump">Whether to request a new launch on this frame.</param>
    /// <param name="isRequestingFlight">true to request a flight action; otherwise, false.</param>
    /// <param name="isRequestingSwim">true to request active swim control while in liquid; otherwise, false.</param>
    /// <param name="isRequestingClimb">true to request a climb action; otherwise, false.</param>
    /// <param name="facingDirection">
    /// An optional vector specifying the desired facing direction.
    /// If null or equal to Vector3d.Zero, the facing direction is not changed.</param>
    /// <param name="canAffordJump">true if the jump action can be afforded; otherwise, false. Defaults to true.</param>
    /// <param name="isRequestingControlledDescent">true to request controlled descent while falling; otherwise, false.</param>
    /// <param name="isHoldingJump">Whether to continue holding an accepted jump on this frame.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetRequest(
        Vector3d direction,
        TrekSpeed speed,
        bool isRequestingJump,
        bool isRequestingFlight,
        bool isRequestingSwim,
        bool isRequestingClimb,
        Vector3d? facingDirection = null,
        bool canAffordJump = true,
        bool isRequestingControlledDescent = false,
        bool isHoldingJump = false)
    {
        Direction = direction;
        FacingDirection = HasExplicitFacing(facingDirection)
            ? facingDirection
            : null;
        Speed = speed;
        IsRequestingJump = isRequestingJump;
        IsHoldingJump = isHoldingJump;
        CanAffordJump = canAffordJump;
        IsRequestingFlight = isRequestingFlight;
        IsRequestingControlledDescent = isRequestingControlledDescent;
        IsRequestingSwim = isRequestingSwim;
        IsRequestingClimb = isRequestingClimb;
    }

    /// <summary>
    /// Sets the transient state for the current frame, including origin, optional foot position, rotation, and optionally direction.
    /// </summary>
    /// <remarks>
    /// If <paramref name="direction"/> is null, the current direction is retained for this frame.
    /// This method is intended for per-frame updates where only some state components may change.
    /// </remarks>
    /// <param name="origin">The new origin position to set for the transient state.</param>
    /// <param name="footPosition">The foot position to set for the transient state, or null to leave it unset.</param>
    /// <param name="rotation">The rotation to apply to the transient state.</param>
    /// <param name="direction">The direction to set for the transient state, or null to preserve the existing direction.</param>
    /// <exception cref="ArgumentException"><paramref name="rotation"/> is zero.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetTransientState(
        Vector3d origin,
        Vector3d? footPosition,
        FixedQuaternion rotation,
        Vector3d? direction)
    {
        ValidateRotation(rotation, nameof(rotation));
        Origin = origin;
        FootPosition = footPosition;
        _rotation = EncodeRotation(rotation);

        // Only update direction if a new value is provided,
        // otherwise preserve the existing direction for this frame.
        if (direction.HasValue)
            Direction = direction.Value;
    }

    /// <summary>Copies the complete frame request.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly TrekRequest Clone() => this;

    /// <summary>Resets all movement data to the initial request defaults.</summary>
    public void Reset() => this = new TrekRequest();

    /// <summary>
    /// Resets only the transient movement data that should be cleared each frame,
    /// while preserving any persistent data that may be set externally.
    /// </summary>
    public void ResetTransient()
    {
        Origin = Vector3d.Zero;
        FootPosition = null;
        Rotation = FixedQuaternion.Identity;
        Direction = Vector3d.Zero;
        IsRequestingJump = false;
        IsHoldingJump = false;
        CanAffordJump = true;
        IsRequestingClimb = false;
    }

    /// <inheritdoc/>
    public void RecordData(IChronicler chronicler)
    {
        // A standalone request can be populated directly. Publish only after every field decodes.
        var staged = this;
        staged.RecordFields(chronicler);
        if (chronicler.Mode == SerializationMode.Loading)
            this = staged;
    }

    private void RecordFields(IChronicler chronicler)
    {
        int schema = 1;
        RecordValues.Look(chronicler, ref schema, "RequestSchema", 0);
        ChronicleGuard.ThrowIfTrue(schema != 1, message: "Unsupported trek request schema.");
        Speed = Speed.Record(chronicler);
        RecordValues.Look(chronicler, ref Origin, "Origin", Vector3d.Zero);
        RecordValues.Look(chronicler, ref FootPosition, "FootPosition", null);
        FixedQuaternion rotation = Rotation;
        RecordValues.Look(chronicler, ref rotation, "Rotation", FixedQuaternion.Identity);
        if (chronicler.Mode == SerializationMode.Loading)
        {
            ChronicleGuard.ThrowIfTrue(rotation == FixedQuaternion.Zero, message: "Invalid trek request rotation.");
            _rotation = EncodeRotation(rotation);
        }
        RecordValues.Look(chronicler, ref Direction, "Direction", Vector3d.Zero);
        RecordValues.Look(chronicler, ref FacingDirection, "FacingDirection", null);
        RecordValues.Look(chronicler, ref IsRequestingJump, "IsRequestingJump", false);
        RecordValues.Look(chronicler, ref IsHoldingJump, "IsHoldingJump", false);
        RecordValues.Look(chronicler, ref CanAffordJump, "CanAffordJump", true);
        RecordValues.Look(chronicler, ref IsRequestingFlight, "IsRequestingFlight", false);
        RecordValues.Look(chronicler, ref IsRequestingControlledDescent, "IsRequestingControlledDescent", false);
        RecordValues.Look(chronicler, ref IsRequestingSwim, "IsRequestingSwim", false);
        RecordValues.Look(chronicler, ref IsRequestingClimb, "IsRequestingClimb", false);
    }

    private static void ValidateRotation(FixedQuaternion rotation, string parameterName) =>
        ChronicleGuard.ThrowIfArgument(rotation == FixedQuaternion.Zero, parameterName,
            "A request rotation must be nonzero. Use FixedQuaternion.Identity for an unchanged orientation.");

    private static FixedQuaternion EncodeRotation(FixedQuaternion rotation) =>
        rotation == FixedQuaternion.Identity ? default : rotation;
}
