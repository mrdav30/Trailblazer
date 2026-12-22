//=======================================================================
// TurnStep.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Navigation.Turning;

/// <summary>One staged decision. Steps through Idle hold the current pose and expose no goal.</summary>
internal enum TurnStep : byte
{
    None, ConsumeCollision, BufferCollision, Idle, Active, Start, Retarget, Aligned
}
