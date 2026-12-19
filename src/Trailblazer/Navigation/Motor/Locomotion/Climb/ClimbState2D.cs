//=======================================================================
// ClimbState2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Identifies the accepted attachment and pinned exit without retaining host permission.</summary>
internal struct ClimbState2D
{
    internal ClimbAffordanceKind Kind;
    internal int AffordanceId;
    internal long Lifetime;
    internal Vector2d? MantleTargetPosition;
}
