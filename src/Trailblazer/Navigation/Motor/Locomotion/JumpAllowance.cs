//=======================================================================
// JumpAllowance.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Navigation.Motor;

/// <summary>Accounts for launches between jump resets in either dimension.</summary>
internal struct JumpAllowance
{
    internal int Count { get; set; }

    internal readonly bool HasRemaining(int maximum) => Count < maximum;

    internal void RegisterLaunch() => Count++;

    internal void Reset() => Count = 0;
}
