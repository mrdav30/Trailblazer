//=======================================================================
// ActiveMantleState2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Describes the renewed side-view grip and proposed mantle exit for this step.</summary>
/// <remarks>On the first step the actor holds the grip but has not yet committed the exit.</remarks>
public readonly struct ActiveMantleState2D
{
    internal ActiveMantleState2D(in ClimbAffordanceSnapshot2D sample)
    {
        Kind = sample.Kind;
        AffordanceId = sample.AffordanceId;
        Lifetime = sample.Lifetime;
        Bottom = sample.Bottom;
        Top = sample.Top;
        FaceRight = sample.FaceRight;
        MantleTargetPosition = sample.MantleTargetPosition.GetValueOrDefault();
    }

    /// <summary>Gets the held affordance kind.</summary>
    public ClimbAffordanceKind Kind { get; }

    /// <summary>Gets the stable host identifier for the grip.</summary>
    public int AffordanceId { get; }

    /// <summary>Gets the host generation distinguishing replacements that reuse an ID.</summary>
    public long Lifetime { get; }

    /// <summary>Gets the lower end of the renewed segment in world-space body centers.</summary>
    public Vector2d Bottom { get; }

    /// <summary>Gets the upper end of the renewed segment in world-space body centers.</summary>
    public Vector2d Top { get; }

    /// <summary>Gets whether the actor should face right on this grip.</summary>
    public bool FaceRight { get; }

    /// <summary>Gets the proposed world-space exit center, pinned after the first accepted attempt.</summary>
    public Vector2d MantleTargetPosition { get; }
}
