//=======================================================================
// IPlanarTravel.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Steering;

/// <summary>Supplies permitted travel after sampling a leg and before proving its bounded target.</summary>
internal interface IPlanarTravel
{
    Fixed64 GetDistance(Vector2d delta, Fixed64 length, Vector2d original);
}
