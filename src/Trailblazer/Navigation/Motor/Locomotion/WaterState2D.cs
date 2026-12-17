//=======================================================================
// WaterState2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Retains the accepted liquid motion and breath timer independently of fresh host evidence.</summary>
internal struct WaterState2D
{
    internal Vector2d Velocity;
    internal Fixed64 Timer;
    internal bool InLiquid;
    internal bool Swimming;
    internal bool Diving;
}
