//=======================================================================
// ClimbAffordanceSnapshot2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using FixedMathSharp.Geometry;

namespace Trailblazer.Navigation.Motor;

/// <summary>Describes a finite side-view climb axis and permissions for this step only.</summary>
public readonly struct ClimbAffordanceSnapshot2D
{
    /// <summary>Creates a ladder or ledge with a strictly rising axis in world-space body centers.</summary>
    /// <remarks>Change the lifetime when reusing an ID or replacing the geometry. Supply a ledge exit only
    /// after checking clearance to that exact center, including while the actor is mantling.</remarks>
    public ClimbAffordanceSnapshot2D(ClimbAffordanceKind kind, int affordanceId, long lifetime,
        Vector2d bottom, Vector2d top, bool faceRight = true, bool canStartClimb = true,
        bool canContinueClimb = true, bool allowDescent = true, bool allowDetachJump = true,
        Vector2d? mantleTargetPosition = null)
    {
        ChronicleGuard.ThrowIfArgument(kind is not (ClimbAffordanceKind.Ladder or ClimbAffordanceKind.Ledge), nameof(kind));
        ChronicleGuard.ThrowIfArgument(lifetime < 0, nameof(lifetime));
        ChronicleGuard.ThrowIfArgument(top.Y <= bottom.Y, nameof(top));
        ChronicleGuard.ThrowIfArgument(mantleTargetPosition.HasValue && kind != ClimbAffordanceKind.Ledge, nameof(mantleTargetPosition));
        Kind = kind;
        AffordanceId = affordanceId;
        Lifetime = lifetime;
        Bottom = bottom;
        Top = top;
        FaceRight = faceRight;
        CanStartClimb = canStartClimb;
        CanContinueClimb = canContinueClimb;
        AllowDescent = allowDescent;
        AllowDetachJump = allowDetachJump;
        MantleTargetPosition = mantleTargetPosition;
    }

    /// <summary>Gets the ladder or ledge category.</summary>
    public ClimbAffordanceKind Kind { get; }

    /// <summary>Gets the host's stable feature ID.</summary>
    public int AffordanceId { get; }

    /// <summary>Gets the feature generation within that ID.</summary>
    public long Lifetime { get; }

    /// <summary>Gets the lower limit of travel.</summary>
    public Vector2d Bottom { get; }

    /// <summary>Gets the upper limit of travel.</summary>
    public Vector2d Top { get; }

    /// <summary>Gets whether the actor faces right into the feature. Directed detach jumps push away from it.</summary>
    public bool FaceRight { get; }

    /// <summary>Gets whether a new grip is available.</summary>
    public bool CanStartClimb { get; }

    /// <summary>Gets whether an existing grip or mantle can continue.</summary>
    public bool CanContinueClimb { get; }

    /// <summary>Gets whether negative input can move toward the bottom.</summary>
    public bool AllowDescent { get; }

    /// <summary>Gets whether Jump may launch from this grip.</summary>
    public bool AllowDetachJump { get; }

    /// <summary>Gets the proposed ledge exit center, subject to any required host validation. Null withdraws the exit.</summary>
    public Vector2d? MantleTargetPosition { get; }

    internal bool Admits(ClimbLocomotion2D climb, Vector2d center)
    {
        if (climb.IsClimbing)
        {
            if (!CanContinueClimb || !ClimbControl.SameGrip(Kind, AffordanceId, Lifetime,
                climb.ActiveClimbKind, climb.AttachmentId, climb.Lifetime))
                return false;
            // A rounded step along an incline need not lie exactly on the original axis.
            // The host renews the same grip. Commit separately rejects off-segment deflections.
            return !climb.IsMantling || MantleTargetPosition is Vector2d exit && climb.MantleTargetPosition.GetValueOrDefault() == exit;
        }

        // Only initial admission uses reach, including the closed end caps.
        return CanStartClimb && new FixedSegment2d(center, center).TryGetCapsuleIntersectionInterval(
            new FixedSegment2d(Bottom, Top), climb.ClimbStartTolerance, out _, out _);
    }
}
