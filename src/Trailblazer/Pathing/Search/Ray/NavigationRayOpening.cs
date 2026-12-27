//=======================================================================
// NavigationRayOpening.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>Identifies the clearance needed on each side of a directed rectangular face.</summary>
internal enum NavigationRayOpening : byte
{
    SingleFace,
    ExactCorner,
    NearStart,
    NearEnd,
    NearBoth
}
