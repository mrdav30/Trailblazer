//=======================================================================
// MotorSignal.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Navigation.Motor;

/// <summary>Marks notifications earned during one accepted operation.</summary>
[Flags]
internal enum MotorSignal
{
    None = 0,
    StopFlight = 1 << 0,
    StopSwim = 1 << 1,
    ClimbSlip = 1 << 2,
    StartMantle = 1 << 3,
    StopClimb = 1 << 4,
    StopWaterBreach = 1 << 5,
    StopJump = 1 << 6,
    LandedFall = 1 << 7,
    StopFall = 1 << 8,
    StartFlight = 1 << 9,
    StartSwim = 1 << 10,
    StartClimb = 1 << 11,
    StartWaterBreach = 1 << 12,
    StartJump = 1 << 13,
    StartFall = 1 << 14,
    MaxFallHeightReached = 1 << 15,
    Drowning = 1 << 16,
}
