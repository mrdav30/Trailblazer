//=======================================================================
// NavTurning.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Runtime.CompilerServices;
using Chronicler;
using FixedMathSharp;

namespace Trailblazer.Navigation.Turning;

/// <summary>
/// Turns one actor toward an active spatial target with room for one buffered successor.
/// </summary>
public partial class NavTurning : IRecordable
{
    #region Constants

    /// <summary>
    /// The minimum physical angular difference (in degrees) required to initiate a turn.
    /// </summary>
    private static readonly Fixed64 _minTurnRequiredAngle =
        Fixed64.FromRaw(0x9520000L); // 0.036407470703125f * 2^32;

    /// <summary>
    /// The physical angular threshold (in degrees) below which a turn is considered complete.
    /// </summary>
    private static readonly Fixed64 _arriveThresholdAngle =
        Fixed64.FromRaw(0x68DB9L); // 0.0001M;

    /// <summary>
    /// The default time-scaled rotation interpolation rate, equal to one eighth per second.
    /// </summary>
    /// <remarks>
    /// Without a positive interpolation override, the per-step interpolation fraction is
    /// <see cref="TurnRate"/> multiplied by the fixed timestep and clamped to [0, 1].
    /// This is not an angle or a fixed angular speed.
    /// </remarks>
    public static readonly Fixed64 DefaultTurnRate = Fixed64.One / 8;

    #endregion

    #region Fields

    /// <summary>
    /// Whether this turning controller is currently allowed to perform turns.
    /// </summary>
    public bool CanTurn = true;

    /// <summary>
    /// Nonnegative interpolation rate per second, multiplied by the fixed step unless a request overrides it.
    /// Use <see cref="CanTurn"/> to pause. A record with a negative rate cannot be loaded.
    /// </summary>
    public Fixed64 TurnRate = DefaultTurnRate;

    // Zero selects the live, time-scaled TurnRate. Each request owns its override.
    private Fixed64 _activeInterpolation;
    private FixedQuaternion? _pendingTarget;
    private Fixed64 _pendingInterpolation;

    /// <summary>
    /// Navigator radius cached so collision auto-turn thresholds can track frame-rate changes.
    /// </summary>
    private Fixed64 _radius;

    private TrailblazerWorldContext? _context;

    /// <summary>
    /// Flag indicating that a collision has occurred and an auto-turn should be considered.
    /// </summary>
    private bool _isColliding;

    #endregion

    #region Properties

    /// <summary>
    /// True when no interpolation is active, even if a successor is waiting.
    /// </summary>
    public bool TargetReached { get; private set; }

    /// <summary>Whether one request is waiting for the next idle, enabled step.</summary>
    public bool HasPendingTurn => _pendingTarget.HasValue;

    /// <summary>
    /// The active or most recent target. A buffered request does not change it.
    /// </summary>
    public FixedQuaternion TargetRotation { get; private set; }

    #endregion

    #region Actions and Functions

    /// <summary>
    /// Optional predicate that determines whether an auto-turn is permitted after a collision.
    /// </summary>
    public Func<bool>? CanTurnOnCollision { get; set; } = null;

    #endregion

    /// <summary>
    /// Constructs and immediately initializes a context-bound <see cref="NavTurning"/>.
    /// </summary>
    public NavTurning(TrailblazerWorldContext context, Fixed64 radius)
    {
        BindContext(context);
        OnInitialize(radius);
    }

    /// <summary>
    /// Binds this turning controller to a world context.
    /// </summary>
    public void BindContext(TrailblazerWorldContext context)
    {
        RequireStandalone();
        BindTurnContext(context);
    }

    internal void BindTurnContext(TrailblazerWorldContext context)
    {
        RequireNoProposal();
        TrailblazerWorldContext.ThrowIfUnusable(context);
        _context = context;
    }

    private TrailblazerWorldContext RequireContext() => _context!;

    private int FrameRate => RequireContext().FrameRate;

    private Fixed64 DeltaTime => RequireContext().DeltaTime;

    /// <summary>
    /// Configures internal thresholds based on the object’s radius and resets turn state.
    /// </summary>
    internal void OnInitialize(Fixed64 radius)
    {
        _radius = radius;
        TargetRotation = FixedQuaternion.Identity;
        CancelTurn();
    }

    /// <summary>Updates body-radius thresholds without resetting active turn state.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void UpdateRadius(Fixed64 radius) => _radius = radius;

    /// <summary>
    /// Advances authoritative rotation toward <see cref="TargetRotation"/>, handling buffered and collision turns.
    /// </summary>
    /// <remarks>
    /// Call once per fixed simulation step with authoritative transform snapshots.
    /// Host presentation interpolation is separate and must not be fed back into these inputs.
    /// </remarks>
    public bool TrySimulateTurn(
        Vector3d position,
        Vector3d lastPosition,
        Vector3d forward,
        FixedQuaternion rotation,
        out FixedQuaternion appliedRotation)
    {
        var proposal = PrepareTurn(position, lastPosition, forward, rotation);
        bool turning = _step is Step.Active or Step.Start;
        appliedRotation = turning ? proposal : FixedQuaternion.Identity;
        Accept(proposal);
        return turning;
    }

    // Recheck after calling the host. It may cancel, pause or submit a higher-priority turn.
    private bool AllowCollisionTurn() =>
        (CanTurnOnCollision?.Invoke() ?? true) && _isColliding && CanStartAutomaticTurn;

    internal bool CanStartAutomaticTurn => CanTurn && TargetReached && !HasPendingTurn;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Fixed64 GetCollisionTurnThreshold()
    {
        Fixed64 threshold = _radius / FrameRate * Fixed64.Half;
        return threshold * threshold;
    }

    /// <summary>
    /// Buffers a direction, replacing only the waiting request. Zero directions and tiny changes are ignored.
    /// A positive interpolation fraction overrides the per-step rate and is capped at one.
    /// </summary>
    public void RequestTurnDirection(
        Vector3d curDirection,
        Vector3d targetDirection,
        Fixed64? interpolation = null)
    {
        RequireNoProposal();
        if (!NeedsTurn(curDirection, targetDirection))
            return;

        _pendingTarget = FixedQuaternion.FromDirection(targetDirection);
        _pendingInterpolation = ClampOverride(interpolation);
    }

    /// <summary>
    /// Replaces the active goal and discards queued and collision intent. An already aligned goal
    /// ends the turn. Zero directions leave all work intact. Rotation changes only on an enabled step.
    /// </summary>
    public void RetargetTurnDirection(
        Vector3d curDirection,
        Vector3d targetDirection,
        Fixed64? interpolation = null)
    {
        RequireNoProposal();
        if (!TryCheckAlignment(curDirection, targetDirection, _minTurnRequiredAngle, out bool aligned))
            return;

        StartTurn(FixedQuaternion.FromDirection(targetDirection), ClampOverride(interpolation));
        _isColliding = false;
        if (aligned)
            StopTurn();
    }

    private void StartTurn(FixedQuaternion target, Fixed64 interpolation)
    {
        TargetRotation = target;
        _activeInterpolation = interpolation;
        TargetReached = false;
        _pendingTarget = null;
        _pendingInterpolation = Fixed64.Zero;
    }

    private static Fixed64 ClampOverride(Fixed64? interpolation) =>
        FixedMath.Clamp(interpolation.GetValueOrDefault(), Fixed64.Zero, Fixed64.One);

    /// <summary>Whether two nonzero directions differ by more than the minimum angle in degrees.</summary>
    public static bool NeedsTurn(
        Vector3d currentForward,
        Vector3d targetDirection,
        Fixed64? minAngle = null) =>
        TryCheckAlignment(currentForward, targetDirection, minAngle ?? _minTurnRequiredAngle, out bool aligned)
        && !aligned;

    /// <summary>
    /// Checks two nonzero directions against a tolerance in degrees, independent of turn requests.
    /// Supply the last accepted forward vector. The default is the request threshold.
    /// </summary>
    public static bool IsAligned(
        Vector3d currentForward, Vector3d targetDirection, Fixed64? toleranceDegrees = null) =>
        TryCheckAlignment(currentForward, targetDirection, toleranceDegrees ?? _minTurnRequiredAngle, out bool aligned)
        && aligned;

    private static bool TryCheckAlignment(Vector3d forward, Vector3d target, Fixed64 tolerance, out bool aligned)
    {
        aligned = false;
        if (forward == Vector3d.Zero || target == Vector3d.Zero)
            return false;

        forward = forward.Normalized;
        target = target.Normalized;
        var dot = Vector3d.Dot(forward, target);
        // Opposite hemispheres cannot be within the tiny request threshold.
        // A host can supply a wider tolerance, including angles beyond 90 degrees.
        if (dot < Fixed64.Zero && tolerance == _minTurnRequiredAngle)
            return true;

        // A dot product alone can round to one for distinct headings.
        aligned = FixedMath.RadToDeg(FixedMath.Atan2(
            Vector3d.Cross(forward, target).Magnitude, dot)) <= tolerance;
        return true;
    }

    /// <summary>Ends only the active interpolation. A buffered successor can start on the next enabled step.</summary>
    public void StopTurn()
    {
        RequireNoProposal();
        TargetReached = true;
        _activeInterpolation = Fixed64.Zero;
    }

    /// <summary>Stops turning and clears the buffered request and deferred collision signal.</summary>
    public void CancelTurn()
    {
        StopTurn();
        _pendingTarget = null;
        _pendingInterpolation = Fixed64.Zero;
        _isColliding = false;
    }

    /// <summary>
    /// Signals that a collision has occurred and an auto-turn should be evaluated on the next call to <see cref="TrySimulateTurn"/>.
    /// </summary>
    public void NotifyCollision()
    {
        RequireNoProposal();
        _isColliding = true;
    }

    /// <inheritdoc />
    public void RecordData(IChronicler chronicler)
    {
        RequireNoProposal();
        if (chronicler.Mode == SerializationMode.Loading)
            RequireStandalone();
        int schemaVersion = 1;
        Fixed64 activeInterpolation = _activeInterpolation;
        bool canTurn = CanTurn;
        Fixed64 turnRate = TurnRate;
        bool targetReached = TargetReached;
        FixedQuaternion targetRotation = TargetRotation;
        FixedQuaternion? pendingTarget = _pendingTarget;
        Fixed64 pendingInterpolation = _pendingInterpolation;
        bool isColliding = _isColliding;
        RecordValues.Look(chronicler, ref schemaVersion, "SchemaVersion", 0);
        RecordValues.Look(chronicler, ref activeInterpolation, "ActiveInterpolation", Fixed64.Zero);
        RecordValues.Look(chronicler, ref canTurn, "CanTurn", true);
        RecordValues.Look(chronicler, ref turnRate, "TurnRate", DefaultTurnRate);
        RecordValues.Look(chronicler, ref targetReached, "TargetReached", true);
        RecordValues.Look(chronicler, ref targetRotation, "TargetRotation", FixedQuaternion.Identity);
        RecordValues.Look(chronicler, ref pendingTarget, "PendingTarget", null);
        RecordValues.Look(chronicler, ref pendingInterpolation, "PendingInterpolation", Fixed64.Zero);
        RecordValues.Look(chronicler, ref isColliding, "IsColliding", false);
        if (chronicler.Mode == SerializationMode.Loading)
        {
            ChronicleGuard.ThrowIfTrue(schemaVersion != 1,
                message: "Serialized turn schema is missing or unsupported.");
            ChronicleGuard.ThrowIfTrue(turnRate < Fixed64.Zero,
                message: "Serialized turn rate must be non-negative.");
            ValidateOverride(activeInterpolation, !targetReached);
            ValidateOverride(pendingInterpolation, pendingTarget.HasValue);
            ChronicleGuard.ThrowIfTrue(targetRotation == FixedQuaternion.Zero || pendingTarget == FixedQuaternion.Zero,
                message: "Serialized turn rotations must be nonzero.");
            HasLoadedRecord = true;
            _activeInterpolation = activeInterpolation;
            CanTurn = canTurn;
            TurnRate = turnRate;
            TargetReached = targetReached;
            TargetRotation = targetRotation;
            _pendingTarget = pendingTarget;
            _pendingInterpolation = pendingInterpolation;
            _isColliding = isColliding;
        }
    }

    internal bool HasLoadedRecord { get; private set; }

    internal void RestoreValidatedTurn(NavTurning staged)
    {
        CanTurn = staged.CanTurn;
        TurnRate = staged.TurnRate;
        TargetReached = staged.TargetReached;
        TargetRotation = staged.TargetRotation;
        _activeInterpolation = staged._activeInterpolation;
        _pendingTarget = staged._pendingTarget;
        _pendingInterpolation = staged._pendingInterpolation;
        _isColliding = staged._isColliding;
    }

    private static void ValidateOverride(Fixed64 fraction, bool hasTarget) =>
        ChronicleGuard.ThrowIfTrue(fraction < Fixed64.Zero || fraction > Fixed64.One
            || (!hasTarget && fraction != Fixed64.Zero),
            message: "A turn override must be a fraction in [0, 1] and requires a target.");
}
