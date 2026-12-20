//=======================================================================
// TurnMode.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Navigation.Turning;

/// <summary>How a fixed step approaches the requested orientation.</summary>
public enum TurnMode : byte
{
    /// <summary>Propose the entire turn, including upright side-view flips.</summary>
    Immediate = 0,

    /// <summary>Apply a fraction of the remaining shortest arc.</summary>
    Interpolated = 1,

    /// <summary>Limit the shortest arc by a speed in radians per second.</summary>
    AngularSpeed = 2
}
