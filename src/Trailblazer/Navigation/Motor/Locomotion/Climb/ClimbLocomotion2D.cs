//=======================================================================
// ClimbLocomotion2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;
using Trailblazer.Support;

namespace Trailblazer.Navigation.Motor;

/// <summary>Controls side-view ladder travel and ledge mantles for one actor.</summary>
/// <remarks>The host must renew the attachment and any mantle clearance on every step, including after restore.</remarks>
public sealed class ClimbLocomotion2D : Locomotion2D
{
    /// <summary>Creates a fresh module with the spatial climb defaults.</summary>
    public static ClimbLocomotion2D Default => new(ClimbLocomotion.DefaultMaxClimbSpeed, ClimbLocomotion.DefaultMaxClimbAcceleration);

    /// <summary>Sets a uniform speed, positive acceleration and a nonnegative attachment tolerance.</summary>
    public ClimbLocomotion2D(Fixed64 maxClimbSpeed, Fixed64 maxClimbAcceleration, Fixed64? climbStartTolerance = null,
        bool canClimb = true, bool validateActiveMantleWithHost = false)
        : this(TrekSpeeds.Uniform(maxClimbSpeed), maxClimbAcceleration, climbStartTolerance, canClimb, validateActiveMantleWithHost) { }

    /// <summary>Creates a module with explicit Slow, Moderate and Fast presets.</summary>
    public static ClimbLocomotion2D WithSpeeds(TrekSpeeds speeds, Fixed64 maxClimbAcceleration, Fixed64? climbStartTolerance = null,
        bool canClimb = true, bool validateActiveMantleWithHost = false) =>
        new(speeds, maxClimbAcceleration, climbStartTolerance, canClimb, validateActiveMantleWithHost);

    private ClimbLocomotion2D(TrekSpeeds speeds, Fixed64 maxClimbAcceleration, Fixed64? climbStartTolerance,
        bool canClimb, bool validateActiveMantleWithHost)
    {
        Speeds = speeds;
        MaxClimbAcceleration = maxClimbAcceleration;
        ClimbStartTolerance = climbStartTolerance ?? ClimbLocomotion.DefaultClimbStartTolerance;
        CanClimb = canClimb;
        ValidateActiveMantleWithHost = validateActiveMantleWithHost;
        ChronicleGuard.ThrowIfArgument(MaxClimbAcceleration <= Fixed64.Zero, nameof(maxClimbAcceleration));
        ChronicleGuard.ThrowIfArgument(ClimbStartTolerance < Fixed64.Zero, nameof(climbStartTolerance));
    }

    /// <summary>Gets the base speeds before directional limits and actor effects.</summary>
    public TrekSpeeds Speeds { get; }

    /// <summary>Gets the climb acceleration in units per second squared.</summary>
    public Fixed64 MaxClimbAcceleration { get; }

    /// <summary>Gets the maximum distance to the climb segment for attachment.</summary>
    public Fixed64 ClimbStartTolerance { get; }

    /// <summary>Gets whether the module permits climbing.</summary>
    public bool CanClimb { get; }

    /// <summary>Gets whether the resolver must implement <see cref="IActiveMantleValidator2D"/>
    /// and approve every proposed mantle step, including the first and last.</summary>
    public bool ValidateActiveMantleWithHost { get; }

    private IClimbAffordanceResolver2D? _resolver;

    /// <summary>Gets or binds this actor's host probe between fixed frames. Without a probe the motor cannot climb.</summary>
    /// <remarks>Bind each new module, including actor copies. Save records never replace a live binding.</remarks>
    public IClimbAffordanceResolver2D? ClimbResolver
    {
        get => _resolver;
        set
        {
            RequireMutable();
            _resolver = value;
        }
    }

    // Only actors with Climb installed need the host geometry for a pending grip.
    internal ClimbAffordanceSnapshot2D Sample;
    internal ClimbState2D State;

    /// <summary>Gets whether the actor is attached, including during a mantle.</summary>
    public bool IsClimbing => State.Kind != ClimbAffordanceKind.None;

    /// <summary>Gets whether the actor is moving toward a pinned ledge exit.</summary>
    public bool IsMantling => State.MantleTargetPosition.HasValue;

    /// <summary>Gets the attached affordance kind or None.</summary>
    public ClimbAffordanceKind ActiveClimbKind => State.Kind;

    /// <summary>Gets the stable host identity or null when detached.</summary>
    public int? AttachmentId => IsClimbing ? State.AffordanceId : null;

    /// <summary>Gets the host registration lifetime of the attachment. Check IsClimbing before using it.</summary>
    public long Lifetime => State.Lifetime;

    /// <summary>Gets the pinned exit center during a mantle.</summary>
    public Vector2d? MantleTargetPosition => State.MantleTargetPosition;

    [Transient]
    internal ClimbState2D Continuation
    {
        get => State;
        private set
        {
            RequireMutable();
            RequireCompatible(value, IsEnabled);
            if (Motor != null && value.Kind != ClimbAffordanceKind.None)
                Motor.ValidateClimb(Motor.Handler.Profile, Motor.Handler.VerticalVelocity, Motor.Handler.JumpCount,
                    Motor.IsGrounded | Motor.CurrentState.CaptureCarrier().HasValue);
            State = value;
        }
    }

    internal override void ClearState() => State = default;

    internal ClimbLocomotion2D CreateForActor() =>
        new(Speeds, MaxClimbAcceleration, ClimbStartTolerance, CanClimb, ValidateActiveMantleWithHost) { IsEnabled = IsEnabled };

    internal void Retune(ClimbLocomotion2D? previous) =>
        State = IsEnabled && CanClimb ? previous?.State ?? default : default;

    internal void Restore(ClimbLocomotion2D loaded)
    {
        RestoreEnablement(loaded);
        State = loaded.State;
    }

    private void RequireCompatible(in ClimbState2D state, bool enabled)
    {
        bool attached = state.Kind != ClimbAffordanceKind.None;
        ChronicleGuard.ThrowIfTrue(state.Lifetime < 0
            | (attached & (!enabled | !CanClimb | (state.Kind != ClimbAffordanceKind.Ladder & state.Kind != ClimbAffordanceKind.Ledge)))
            | (!attached & (state.AffordanceId != 0 | state.Lifetime != 0))
            | (state.MantleTargetPosition.HasValue & state.Kind != ClimbAffordanceKind.Ledge),
            message: "Invalid planar climb attachment or mantle.");
    }

    private protected override void RecordState(IChronicler chronicler, bool enabled)
    {
        var (speed, acceleration, tolerance) = (Speeds, MaxClimbAcceleration, ClimbStartTolerance);
        bool? canClimb = CanClimb;
        bool? validate = ValidateActiveMantleWithHost;
        speed = Speeds.Record(chronicler);
        RecordValues.Look(chronicler, ref acceleration, "MaxClimbAcceleration", Fixed64.Zero);
        RecordValues.Look(chronicler, ref tolerance, "ClimbStartTolerance", -Fixed64.One);
        RecordValues.Look(chronicler, ref canClimb, "CanClimb", null);
        RecordValues.Look(chronicler, ref validate, "ValidateActiveMantleWithHost", null);
        ChronicleGuard.ThrowIfTrue(speed != Speeds | acceleration != MaxClimbAcceleration
            | tolerance != ClimbStartTolerance | canClimb != CanClimb | validate != ValidateActiveMantleWithHost,
            message: "Serialized planar Climb tuning must match the installed profile.");

        var state = State;
        int? id = state.AffordanceId;
        bool? mantling = IsMantling;
        // Surface is spatial-only. A missing kind must fail instead of restoring a detached actor.
        RecordValues.Look(chronicler, ref state.Kind, "ActiveClimbKind", ClimbAffordanceKind.Surface);
        RecordValues.Look(chronicler, ref id, "AttachmentId", null);
        RecordValues.Look(chronicler, ref state.Lifetime, "Lifetime", -1L);
        RecordValues.Look(chronicler, ref mantling, "IsMantling", null);
        RecordValues.Look(chronicler, ref state.MantleTargetPosition, "MantleTargetPosition", null);
        ChronicleGuard.ThrowIfTrue(!id.HasValue | mantling != state.MantleTargetPosition.HasValue,
            message: "Missing or inconsistent planar Climb continuation.");
        state.AffordanceId = id.GetValueOrDefault();
        RequireCompatible(state, enabled);
        if (chronicler.Mode == SerializationMode.Loading)
            State = state;
    }
}
