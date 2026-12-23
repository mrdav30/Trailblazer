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
    /// <summary>Whether the controller can advance a request on the next step.</summary>
    public bool CanTurn = true;

    /// <summary>Live policy for requests without an interpolation override. Defaults to one eighth per second.</summary>
    public TurnSettings Settings { get; set; } = TurnSettings.Interpolated(Fixed64.One / 8);

    private TurnRequests<FixedQuaternion> _requests;

    private CollisionTurn<Vector3d> _collision;

    private TrailblazerWorldContext? _context;

    #region Properties

    /// <summary>
    /// True when no turn is active, even if a successor is waiting.
    /// </summary>
    public bool TargetReached => _requests.TargetReached;

    /// <summary>Whether one request is waiting for the next idle, enabled step.</summary>
    public bool HasPendingTurn => _requests.PendingTarget.HasValue;

    /// <summary>
    /// The active or most recent target. A buffered request does not change it.
    /// </summary>
    public FixedQuaternion TargetRotation => _requests.Target;

    #endregion

    #region Actions and Functions

    /// <summary>
    /// Optional predicate that determines whether an auto-turn is permitted after a collision.
    /// </summary>
    public Func<bool>? CanTurnOnCollision
    {
        get => _collision.Predicate;
        set => _collision.Predicate = value;
    }

    /// <summary>Body radius in world units used to filter small collision movements.</summary>
    public Fixed64 CollisionRadius => _collision.Radius;

    #endregion

    /// <summary>
    /// Constructs and immediately initializes a context-bound <see cref="NavTurning"/>.
    /// </summary>
    public NavTurning(TrailblazerWorldContext context, Fixed64 radius)
    {
        ChronicleGuard.ThrowIfArgument(radius < Fixed64.Zero, nameof(radius));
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
        _collision.Radius = radius;
        _requests.Target = FixedQuaternion.Identity;
        CancelTurn();
    }

    /// <summary>Updates body-radius thresholds without resetting active turn state.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void UpdateRadius(Fixed64 radius) => _collision.Radius = radius;

    /// <summary>
    /// Advances authoritative rotation toward <see cref="TargetRotation"/>, handling buffered and collision turns.
    /// </summary>
    /// <remarks>
    /// Call once per fixed simulation step with authoritative transform snapshots.
    /// Host presentation interpolation is separate and must not be fed back into these inputs.
    /// </remarks>
    /// <returns>True for an active turn. Otherwise the output holds the supplied rotation.</returns>
    public bool TrySimulateTurn(
        Vector3d position,
        Vector3d lastPosition,
        Vector3d forward,
        FixedQuaternion rotation,
        out FixedQuaternion appliedRotation)
    {
        var proposal = Simulate(position, lastPosition, forward, rotation);
        bool turning = _step is TurnStep.Active or TurnStep.Start;
        appliedRotation = proposal;
        Accept(proposal);
        return turning;
    }

    internal bool CanStartAutomaticTurn => CanTurn && TargetReached && !HasPendingTurn;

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
        var fraction = ClampOverride(interpolation);
        if (!NeedsTurn(curDirection, targetDirection))
            return;

        _requests.Buffer(FixedQuaternion.FromDirection(targetDirection), fraction);
    }

    /// <summary>
    /// Replaces the active goal and discards queued and collision intent. An already aligned goal
    /// ends the turn. Zero directions leave all work intact. Rotation changes only on an enabled step.
    /// An optional positive per-step fraction overrides Settings and is capped at one.
    /// </summary>
    public void RetargetTurnDirection(
        Vector3d curDirection,
        Vector3d targetDirection,
        Fixed64? interpolation = null)
    {
        RequireNoProposal();
        var fraction = ClampOverride(interpolation);
        if (!TryCheckAlignment(curDirection, targetDirection, TurnSettings.MinimumTurnDegrees, out bool aligned))
            return;

        _requests.Start(FixedQuaternion.FromDirection(targetDirection), fraction);
        _collision.Clear();
        if (aligned)
            StopTurn();
    }

    private static Fixed64 ClampOverride(Fixed64? interpolation) =>
        FixedMath.Min(TurnSettings.OverrideRate(interpolation), Fixed64.One);

    /// <summary>Whether two nonzero directions differ by more than the nonnegative minimum angle in degrees.</summary>
    public static bool NeedsTurn(
        Vector3d currentForward,
        Vector3d targetDirection,
        Fixed64? minAngle = null) =>
        TryCheckAlignment(currentForward, targetDirection, minAngle ?? TurnSettings.MinimumTurnDegrees, out bool aligned)
        && !aligned;

    /// <summary>
    /// Checks two nonzero directions against a nonnegative tolerance in degrees, independent of turn requests.
    /// Supply the last accepted forward vector. The default is the request threshold.
    /// </summary>
    public static bool IsAligned(
        Vector3d currentForward, Vector3d targetDirection, Fixed64? toleranceDegrees = null) =>
        TryCheckAlignment(currentForward, targetDirection, toleranceDegrees ?? TurnSettings.MinimumTurnDegrees, out bool aligned)
        && aligned;

    private static bool TryCheckAlignment(Vector3d forward, Vector3d target, Fixed64 tolerance, out bool aligned)
    {
        aligned = false;
        if (forward == Vector3d.Zero || target == Vector3d.Zero)
            return false;

        ChronicleGuard.ThrowIfArgument(tolerance < Fixed64.Zero, nameof(tolerance));
        if (forward == target)
        {
            aligned = true;
            return true;
        }

        // Normalize the two value parameters in place. The parameterless
        // overload copies the normalized result back into the vector.
        forward.NormalizeInPlace(out _);
        target.NormalizeInPlace(out _);
        var dot = Vector3d.Dot(forward, target);
        // Opposite hemispheres cannot be within the tiny request threshold.
        // A host can supply a wider tolerance, including angles beyond 90 degrees.
        if (dot < Fixed64.Zero && tolerance == TurnSettings.MinimumTurnDegrees)
            return true;

        // A dot product alone can round to one for distinct headings.
        aligned = FixedMath.RadToDeg(FixedMath.Atan2(
            Vector3d.Cross(forward, target).Magnitude, dot)) <= tolerance;
        return true;
    }

    /// <summary>Ends only the active turn. A buffered successor can start on the next enabled step.</summary>
    public void StopTurn()
    {
        RequireNoProposal();
        _requests.Stop();
    }

    /// <summary>Stops turning and clears the buffered request and deferred collision signal.</summary>
    public void CancelTurn()
    {
        RequireNoProposal();
        _requests.Cancel();
        _collision.Clear();
    }

    /// <summary>
    /// Arms a standalone turn to sample future position pairs until movement qualifies. For an installed turn, notify the Navigator.
    /// </summary>
    public void NotifyCollision()
    {
        RequireStandalone();
        RequireNoProposal();
        _collision.Report(default);
    }

    /// <summary>Reports accepted world-space displacement excluding carry. A zero sample has no heading.</summary>
    /// <remarks>The latest nonzero report survives pause and veto independently of later motion.</remarks>
    public void NotifyCollision(Vector3d acceptedDisplacement)
    {
        RequireNoProposal();
        _collision.RequireOutsideCallback();
        if (acceptedDisplacement == default)
            return;
        _collision.Report(acceptedDisplacement);
    }

    /// <inheritdoc />
    public void RecordData(IChronicler chronicler)
    {
        RequireNoProposal();
        if (chronicler.Mode == SerializationMode.Loading)
            RequireStandalone();
        int schemaVersion = 2;
        var requests = _requests;
        bool canTurn = CanTurn;
        bool isColliding = _collision.Armed;
        var travel = _collision.Travel;
        RecordValues.Look(chronicler, ref schemaVersion, "SchemaVersion", 0);
        RecordValues.Look(chronicler, ref requests.ActiveRate, "ActiveInterpolation", Fixed64.Zero);
        RecordValues.Look(chronicler, ref canTurn, "CanTurn", true);
        var settings = Settings.Record(chronicler);
        RecordValues.Look(chronicler, ref requests.TargetReached, "TargetReached", true);
        RecordValues.Look(chronicler, ref requests.Target, "TargetRotation", FixedQuaternion.Identity);
        RecordValues.Look(chronicler, ref requests.PendingTarget, "PendingTarget", null);
        RecordValues.Look(chronicler, ref requests.PendingRate, "PendingInterpolation", Fixed64.Zero);
        RecordValues.Look(chronicler, ref isColliding, "IsColliding", false);
        RecordValues.Look(chronicler, ref travel, "CollisionTravel", Vector3d.Zero);
        if (chronicler.Mode == SerializationMode.Loading)
        {
            ChronicleGuard.ThrowIfTrue(!isColliding && travel != default,
                message: "Saved collision travel requires an armed signal.");
            ChronicleGuard.ThrowIfTrue(schemaVersion != 2,
                message: "Serialized turn schema is missing or unsupported.");
            ValidateOverride(requests.ActiveRate, !requests.TargetReached);
            ValidateOverride(requests.PendingRate, requests.PendingTarget.HasValue);
            ChronicleGuard.ThrowIfTrue(requests.Target == FixedQuaternion.Zero || requests.PendingTarget == FixedQuaternion.Zero,
                message: "Serialized turn rotations must be nonzero.");
            HasLoadedRecord = true;
            _requests = requests;
            CanTurn = canTurn;
            Settings = settings;
            _collision.Armed = isColliding;
            _collision.Travel = travel;
        }
    }

    internal bool HasLoadedRecord { get; private set; }

    internal void RestoreValidatedTurn(NavTurning staged)
    {
        CanTurn = staged.CanTurn;
        Settings = staged.Settings;
        _requests = staged._requests;
        _collision.Armed = staged._collision.Armed;
        _collision.Travel = staged._collision.Travel;
    }

    private static void ValidateOverride(Fixed64 fraction, bool hasTarget) =>
        ChronicleGuard.ThrowIfTrue(fraction < Fixed64.Zero || fraction > Fixed64.One
            || (!hasTarget && fraction != Fixed64.Zero),
            message: "A turn override must be a fraction in [0, 1] and requires a target.");
}
