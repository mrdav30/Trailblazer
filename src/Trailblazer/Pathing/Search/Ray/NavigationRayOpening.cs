//=======================================================================
// NavigationRayOpening.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>Identifies the clearance needed on each side of a directed rectangular face.</summary>
[System.Flags]
internal enum NavigationRayOpening : byte
{
    SingleFace = 0,
    ExactCorner = 1,
    NearStart = 2,
    NearEnd = 4,
    NearBoth = NearStart | NearEnd,
    // Face-relative materialization is independent of shoulder clearance.
    ShortLeg = 8,
    // This incoming face proved all four cells, including the opposite side.
    ProvedCorner = ExactCorner | 16
}
