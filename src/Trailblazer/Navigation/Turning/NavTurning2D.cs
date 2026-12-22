//=======================================================================
// NavTurning2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Runtime.CompilerServices;
using Chronicler;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Turning;

/// <summary>
/// Turns one top-down actor in radians or flips an upright side-view actor horizontally.
/// The host supplies the accepted orientation each step. No motor or map is required.
/// </summary>
public sealed partial class NavTurning2D : IRecordable
{
    private TrailblazerWorldContext _context;
    // Top-down goals are canonical radians. Side-view goals are horizontal signs,
    // independent of the collider's rotation, which stays zero.
    private TurnRequests<Fixed64> _requests;
    private TurnSettings _settings;
    private StandaloneTurnFrame _frame;
    internal bool NavigatorOwned { get; set; }

    private CollisionTurn<Vector2d> _collision;

    /// <summary>Body radius in world units used to filter small collision movements.</summary>
    public Fixed64 CollisionRadius
    {
        get => _collision.Radius;
        internal set => _collision.Radius = value;
    }

    /// <summary>Optional host predicate. Return false to retry the same displacement on a later idle step.</summary>
    public Func<bool>? CanTurnOnCollision
    {
        get => _collision.Predicate;
        set => _collision.Predicate = value;
    }

    /// <summary>Reports accepted displacement excluding carry. Only horizontal movement matters in side-view.</summary>
    /// <remarks>The latest nonzero report survives pause and veto independently of later motion.</remarks>
    public void NotifyCollision(Vector2d acceptedDisplacement)
    {
        RequireNoProposal();
        _collision.RequireOutsideCallback();
        if (Mode == NavigationMode2D.SideView)
            acceptedDisplacement.Y = default;
        if (acceptedDisplacement != default)
            _collision.Report(acceptedDisplacement);
    }

    /// <summary>Creates an idle controller facing Right. Top-down angular speed starts at zero.</summary>
    public NavTurning2D(TrailblazerWorldContext context, NavigationMode2D mode)
        : this(context, mode, Fixed64.Zero) { }

    /// <summary>Creates a turn with a nonnegative collision radius in world units.</summary>
    public NavTurning2D(TrailblazerWorldContext context, NavigationMode2D mode, Fixed64 radius)
    {
        ChronicleGuard.ThrowIfArgument(radius < Fixed64.Zero, nameof(radius));
        CollisionRadius = radius;
        TrailblazerWorldContext.ThrowIfUnusable(context);
        ChronicleGuard.ThrowIfArgument(mode is not NavigationMode2D.TopDown and not NavigationMode2D.SideView, nameof(mode));
        _context = context;
        Mode = mode;
        if (mode == NavigationMode2D.TopDown)
            _settings = TurnSettings.AngularSpeed(Fixed64.Zero);
        _requests.TargetReached = true;
        _requests.Target = mode == NavigationMode2D.TopDown ? Fixed64.Zero : Fixed64.One;
    }

    /// <summary>The fixed orientation convention selected at construction.</summary>
    public NavigationMode2D Mode { get; }

    /// <summary>Set false to pause future steps without clearing either request.</summary>
    public bool CanTurn { get; set; } = true;

    /// <summary>Live policy for requests without a speed override. Side-view accepts only immediate flips.</summary>
    public TurnSettings Settings
    {
        get => _settings;
        set
        {
            ChronicleGuard.ThrowIfArgument(Mode == NavigationMode2D.SideView && value.Mode != TurnMode.Immediate,
                nameof(value), "Side-view facing can only flip immediately.");
            _settings = value;
        }
    }

    /// <summary>True when no turn is active. A successor can still be waiting.</summary>
    public bool TargetReached => _requests.TargetReached;

    /// <summary>Whether a turn is waiting for the next idle, enabled step.</summary>
    public bool HasPendingTurn => _requests.PendingTarget.HasValue;

    /// <summary>Whether a proposal, including an idle step, awaits acceptance or abort.</summary>
    public bool IsTurnPrepared => _step != TurnStep.None;

    /// <summary>Active or last target rotation in [-π, π). Side-view colliders stay at zero.</summary>
    public Fixed64 TargetRotationRadians => Mode == NavigationMode2D.TopDown ? _requests.Target : Fixed64.Zero;

    /// <summary>The active or most recent target direction. A buffered request leaves it unchanged.</summary>
    public Vector2d TargetFacing => Mode == NavigationMode2D.TopDown
        ? Vector2d.Rotate(Vector2d.Right, _requests.Target)
        : new Vector2d(_requests.Target, Fixed64.Zero);

    /// <summary>Rebinds the fixed clock between proposals without changing requests.</summary>
    public void BindContext(TrailblazerWorldContext context)
    {
        RequireStandalone();
        RequireNoProposal();
        TrailblazerWorldContext.ThrowIfUnusable(context);
        _context = context;
    }

    /// <summary>
    /// Buffers a top-down direction. An optional positive radians-per-second override
    /// belongs to this request. Zero directions and already aligned requests are ignored.
    /// </summary>
    public void RequestTurnDirection(Fixed64 currentRotationRadians, Vector2d targetDirection,
        Fixed64? turnRateRadians = null) =>
        Aim(currentRotationRadians, targetDirection, turnRateRadians, replace: false);

    /// <summary>
    /// Replaces both top-down requests, stopping if aligned. A zero direction leaves both intact.
    /// An optional positive radians-per-second override belongs only to this goal.
    /// </summary>
    public void RetargetTurnDirection(Fixed64 currentRotationRadians, Vector2d targetDirection,
        Fixed64? turnRateRadians = null) =>
        Aim(currentRotationRadians, targetDirection, turnRateRadians, replace: true);

    /// <summary>Buffers a horizontal side-view flip. Zero and same-facing requests are ignored.</summary>
    public void RequestTurnDirection(Vector2d currentFacing, Vector2d targetDirection) =>
        AimHorizontal(currentFacing, targetDirection, replace: false);

    /// <summary>Replaces both side-view requests with a horizontal facing, stopping if aligned.</summary>
    public void RetargetTurnDirection(Vector2d currentFacing, Vector2d targetDirection) =>
        AimHorizontal(currentFacing, targetDirection, replace: true);

    /// <summary>Stops the active turn while preserving the buffered successor.</summary>
    public void StopTurn()
    {
        RequireNoProposal();
        _requests.Stop();
    }

    /// <summary>Clears active, buffered and deferred collision work.</summary>
    public void CancelTurn()
    {
        RequireNoProposal();
        _requests.Cancel();
        _collision.Clear();
    }

    /// <summary>Proposes top-down radians from the accepted angle. Commit or abort even when idle.</summary>
    public Fixed64 PrepareTurn(Fixed64 rotationRadians)
    {
        RequireMode(NavigationMode2D.TopDown);
        return PrepareStandaloneMotion(NavigationPose2D.WrapRadians(rotationRadians), null, default);
    }

    /// <summary>Stages a top-down turn for this frame without changing committed requests.</summary>
    /// <remarks>At a positive rate or in immediate mode, a nonzero facing replaces both requests
    /// on commit. Without explicit aim, only an idle actor follows the voluntary travel heading.
    /// Omit travel to strafe. Abort if resolution fails.</remarks>
    public Fixed64 PrepareTurn(Fixed64 rotationRadians, Vector2d? facing, Vector2d travelHeading = default)
    {
        RequireMode(NavigationMode2D.TopDown);
        return PrepareStandaloneMotion(NavigationPose2D.WrapRadians(rotationRadians), facing, travelHeading);
    }

    private Fixed64 StepRate => _step switch
    {
        TurnStep.Active => _requests.ActiveRate,
        TurnStep.Start => _requests.PendingRate,
        _ => default
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Fixed64 Propose(Fixed64 rotation, Fixed64 delta)
    {
        if (_step <= TurnStep.Idle || _step == TurnStep.Aligned)
            return rotation;
        Fixed64 rate = StepRate;
        if (rate == Fixed64.Zero)
        {
            if (_settings.Mode != TurnMode.AngularSpeed)
                return Interpolate(rotation, _nextTarget, _settings.Fraction(delta));
            rate = _settings.Rate;
        }

        var limit = rate * delta;
        return NavigationPose2D.WrapDelta(NavigationPose2D.TurnTowards(rotation, _nextTarget, limit));
    }

    private static Fixed64 Interpolate(Fixed64 rotation, Fixed64 target, Fixed64 fraction)
    {
        if (fraction == Fixed64.One)
            return target;
        if (fraction == Fixed64.Zero)
            return rotation;
        // A positive fraction can round the last increment to zero. Still
        // propose the exact goal inside the arrival tolerance.
        var difference = NavigationPose2D.WrapDelta(target - rotation);
        var step = difference * fraction;
        return FixedMath.Abs(difference - step) <= TurnSettings.ArrivalRadians
            ? target : NavigationPose2D.WrapRadians(rotation + step);
    }

    /// <summary>Proposes a horizontal unit facing from the accepted nonzero side-view direction.</summary>
    public Vector2d PrepareTurn(Vector2d facing)
    {
        RequireMode(NavigationMode2D.SideView);
        var sign = PrepareStandaloneMotion(NavigationPose2D.HorizontalSign(facing), null, default);
        return new Vector2d(sign, Fixed64.Zero);
    }

    /// <summary>Stages a logical side-view flip. The collider stays upright.</summary>
    /// <remarks>Use a horizontal facing to override travel for this frame. Only the horizontal
    /// component of travel can start a flip. Leave the turn idle while a grip controls facing.</remarks>
    public Vector2d PrepareTurn(Vector2d currentFacing, Vector2d? facing, Vector2d travelHeading = default)
    {
        RequireMode(NavigationMode2D.SideView);
        ChronicleGuard.ThrowIfArgument(facing is Vector2d aim && aim.Y != Fixed64.Zero, nameof(facing));
        var sign = PrepareStandaloneMotion(NavigationPose2D.HorizontalSign(currentFacing), facing, travelHeading);
        return new Vector2d(sign, Fixed64.Zero);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Fixed64 PrepareStandaloneMotion(Fixed64 current, Vector2d? facing, Vector2d travelHeading)
    {
        RequireStandalone();
        RequireNoProposal();
        var delta = _frame.Capture(_context);
        return PrepareMotion(current, facing == Vector2d.Zero ? null : facing, travelHeading, delta);
    }

    /// <summary>Commits the actual top-down angle. Clipped or rejected turns keep their target.</summary>
    public void CommitTurn(Fixed64 acceptedRotationRadians)
    {
        RequireMode(NavigationMode2D.TopDown);
        Accept(NavigationPose2D.WrapRadians(acceptedRotationRadians));
    }

    /// <summary>Commits a top-down turn through a host with a lossy angle format.</summary>
    /// <remarks>Supply the actual angle. Set <paramref name="acceptedTurnProposal"/> only when the
    /// host accepted the exact encoded proposal and no additional rotation intervened.</remarks>
    public void CommitTurn(Fixed64 acceptedRotationRadians, bool acceptedTurnProposal)
    {
        // Match Navigator2D's final-step check. An intermediate proposal
        // can itself round onto the target, so keep the actual angle then.
        CommitTurn(acceptedTurnProposal && ProposedGoal ? _proposal : acceptedRotationRadians);
    }

    /// <summary>Commits the accepted nonzero horizontal facing independently of translation.</summary>
    public void CommitTurn(Vector2d acceptedFacing)
    {
        RequireMode(NavigationMode2D.SideView);
        Accept(NavigationPose2D.HorizontalSign(acceptedFacing));
    }

    /// <summary>Discards a proposal without consuming either request, even after a clock reset.</summary>
    public void AbortTurn()
    {
        RequireStandalone();
        DiscardStep();
    }

    /// <summary>Accepts a full top-down step. Returns false when idle or paused and outputs the current angle.</summary>
    public bool TrySimulateTurn(Fixed64 rotationRadians, out Fixed64 appliedRotationRadians)
    {
        appliedRotationRadians = PrepareTurn(rotationRadians);
        return Accept(appliedRotationRadians);
    }

    /// <summary>Accepts a full side-view step. Returns false when idle or paused and outputs the current facing.</summary>
    public bool TrySimulateTurn(Vector2d facing, out Vector2d appliedFacing)
    {
        appliedFacing = PrepareTurn(facing);
        return Accept(appliedFacing.X);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool Accept(Fixed64 accepted)
    {
        RequireStandalone();
        ChronicleGuard.ThrowIfTrue(!IsTurnPrepared, message: "Prepare a turn before committing it.");
        _frame.Validate(_context);
        return CommitStep(accepted);
    }

    private void RequireStandalone() =>
        ChronicleGuard.ThrowIfTrue(NavigatorOwned || _collision.Evaluating, message: "Step and restore this turn through its owning Navigator2D.");

    private void RequireNoProposal() =>
        ChronicleGuard.ThrowIfTrue(IsTurnPrepared,
            message: "Commit or abort the prepared turn before changing turn intent or recording state.");

    private void RequireMode(NavigationMode2D expected) =>
        ChronicleGuard.ThrowIfTrue(Mode != expected,
            message: "Use radians for top-down turns and horizontal vectors for side-view turns.");
}
