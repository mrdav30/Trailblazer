//=======================================================================
// JumpState2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler.Timing;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Holds a side-view impulse and its timing. The motor stages a copy until host acceptance.</summary>
internal struct JumpState2D
{
    internal ChronicleTimestamp Start;
    internal Vector2d Direction;
    internal Fixed64 Horizontal;
    internal Fixed64 HoldDuration;
    internal Fixed64? Cooldown;
}
