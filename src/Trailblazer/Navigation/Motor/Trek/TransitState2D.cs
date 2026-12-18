//=======================================================================
// TransitState2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <summary>Exposes the accepted planar contact and the contact at the start of the last committed step.</summary>
/// <remarks>Owned by one motor. A refresh corrects the current observation without advancing history.
/// Read <see cref="Medium"/> for physical evidence and the Navigator for route progress.</remarks>
public sealed class TransitState2D
{
    // Materialize nullable history only on request. Wrapping the full sample during every
    // commit adds a temporary copy even for actors whose host never reads history.
    private TrekCondition2D _current;
    private TrekCondition2D _previous;
    private bool _hasPrevious;
    private (int Id, NavigationPose2D Pose, Vector2d Anchor)? _restoredCarrier;

    internal TransitState2D() { }

    /// <summary>Gets the physical medium indicated by the current sample.</summary>
    public TraversalMedium Medium => _current.Medium;

    /// <summary>Gets the observation before the last accepted step, or null before the first commit or after invalidation.</summary>
    public TrekCondition2D? PreviousState => _hasPrevious ? _previous : null;

    /// <summary>Gets the prior physical medium, or Unknown when it could not be established.</summary>
    public TraversalMedium PreviousMedium => _hasPrevious ? _previous.Medium : TraversalMedium.Unknown;

    /// <summary>Gets the result of the host's support probe.</summary>
    public NavigationSupportStatus SupportStatus => _current.SupportStatus;

    /// <summary>Gets the physical witness, including steep slopes and floors beneath liquid.</summary>
    public NavigationSupport2D? Support => _current.Support;

    /// <summary>Gets the support inclination in degrees, or zero without a witness.</summary>
    public Fixed64 SlopeAngle => _current.SlopeAngle;

    /// <summary>Gets whether the actor is using walkable side-view support.</summary>
    public bool IsGrounded { get; private set; }

    /// <summary>Gets whether the actor was grounded at the start of the last accepted step.</summary>
    public bool WasGrounded { get; private set; }

    /// <summary>Gets the water observation, or null when the host did not sample water.</summary>
    public NavigationWaterContact2D? WaterContact => _current.Water;

    /// <summary>Gets whether the host reported submersion at the accepted pose, even without Water installed.</summary>
    public bool IsSubmerged { get; private set; }

    /// <summary>Gets whether the actor was submerged at the start of the last accepted step.</summary>
    public bool WasSubmerged { get; private set; }

    /// <summary>Returns a snapshot of the current physical observation.</summary>
    public TrekCondition2D ToTrekCondition() => _current;

    internal void Advance(in NavigationMotionResult2D result, bool grounded)
    {
        _previous = _current;
        _hasPrevious = true;
        WasGrounded = IsGrounded;
        WasSubmerged = IsSubmerged;
        Apply(result, grounded);
    }

    internal void Refresh(in NavigationMotionResult2D result, bool grounded) =>
        Apply(RebindRestoredCarrier(result, grounded), grounded);

    private void Apply(in NavigationMotionResult2D result, bool grounded)
    {
        _restoredCarrier = null;
        _current = result.Condition;
        IsGrounded = grounded;
        IsSubmerged = _current.Water is NavigationWaterContact2D water && water.IsSubmerged(result.Accepted.Center);
    }

    internal void Reset(NavigationMode2D mode, (int Id, NavigationPose2D Pose, Vector2d Anchor)? carrier = null)
    {
        _current = new TrekCondition2D(mode == NavigationMode2D.TopDown
            ? NavigationSupportStatus.NotApplicable : NavigationSupportStatus.Unavailable);
        _hasPrevious = false;
        IsGrounded = WasGrounded = IsSubmerged = WasSubmerged = false;
        _restoredCarrier = carrier;
    }

    internal (int Id, NavigationPose2D Pose, Vector2d Anchor)? CaptureCarrier()
    {
        if (IsGrounded && Support!.Value.Carrier is NavigationCarrier2D sampled)
            return (sampled.StableId, sampled.Pose, sampled.LocalAnchor);
        return _restoredCarrier;
    }

    private NavigationMotionResult2D RebindRestoredCarrier(in NavigationMotionResult2D result, bool grounded)
    {
        if (!grounded || _restoredCarrier is not { } prior)
            return result;
        var sample = result.Condition.Support!.Value;
        if (sample.Carrier is not NavigationCarrier2D fresh || (fresh.StableId != prior.Id
                | fresh.Pose.Center != prior.Pose.Center | fresh.Pose.RotationRadians != prior.Pose.RotationRadians))
            return result;
        var rebound = new NavigationCarrier2D(fresh.StableId, fresh.Lifetime, fresh.Pose, prior.Anchor);
        return new NavigationMotionResult2D(result.Accepted, result.Condition.SupportStatus,
            new NavigationSupport2D(sample.Point, sample.Normal, sample.Friction, rebound), result.Condition.Water);
    }
}
