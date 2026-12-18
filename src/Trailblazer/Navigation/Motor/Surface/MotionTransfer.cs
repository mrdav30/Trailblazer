//=======================================================================
// MotionTransfer.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Navigation.Motor;

/// <summary>
/// Selects departure-velocity transfer or extended attachment to a moving platform.
/// </summary>
/// <remarks>
/// Supply this policy on the grounded contact. An attached rider receives the current
/// step's carry even on a proposed jump. The host may drop contact on departure.
/// Flight, climbing and an ongoing jump suppress attachment motion.
/// </remarks>
public enum MotionTransfer : byte
{
    /// <summary>Carry the attached rider without transferring speed on departure.</summary>
    None = 0,

    /// <summary>Give Move the initial speed when leaving Solid for Gas. Steering can change it.</summary>
    InitTransfer = 1,

    /// <summary>
    /// Keep horizontal anchor speed separate from Move after leaving Solid for Gas.
    /// Accepted lift contributes to initial vertical speed once.
    /// </summary>
    /// <remarks>
    /// A clipped departure loses transfer on the clipped horizontal axis. Subsequent clipping
    /// scales each axis independently. Landing, a new jump, flight, climbing or water ends drift.
    /// </remarks>
    PermaTransfer = 2,

    /// <summary>Continue following an eligible anchor after walking off the edge without transferring speed.</summary>
    PermaLocked = 3
}
