//=======================================================================
// MotorNotifications.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Holds one commit's signals and values that may no longer be available after reconciliation.</summary>
internal struct MotorNotifications
{
    internal MotorSignal Signals;
    internal Fixed64 JumpDuration;
    internal Fixed64 FallHeight;
    internal Fixed64 UnderwaterTimer;

    internal readonly void Send(MotorSignal signal, Action? listener)
    {
        if ((Signals & signal) != 0)
            listener?.Invoke();
    }

    internal readonly void Send<T>(MotorSignal signal, Action<T>? listener, in T value)
    {
        if ((Signals & signal) != 0)
            listener?.Invoke(value);
    }

    // Two representable elevations can have a drop larger than Fixed64.MaxValue.
    // A landing reports the largest representable height. A continued fall still
    // exceeds even a maximum limit when its exact height cannot fit.
    internal void TrackFall(Fixed64 start, Fixed64 end, Fixed64 limit, bool landed)
    {
        if (start <= end)
            return;

        bool fits = Fixed64.TrySubtract(start, end, out var height);
        if (landed)
        {
            Signals |= MotorSignal.StopFall;
            FallHeight = fits ? height : Fixed64.MaxValue;
        }
        else if (!fits || height > limit)
            Signals |= MotorSignal.MaxFallHeightReached;
    }

    internal void TrackClimb(bool held, bool gripping, bool mantleStarted, bool slipped)
    {
        if (held != gripping)
            Signals |= gripping ? MotorSignal.StartClimb : MotorSignal.StopClimb;
        if (mantleStarted)
            Signals |= MotorSignal.StartMantle;
        if (held && slipped)
            Signals |= MotorSignal.ClimbSlip;
    }

    internal void TrackControl(bool wasFlying, bool flying, bool wasSwimming, bool swimming)
    {
        if (wasFlying != flying)
            Signals |= flying ? MotorSignal.StartFlight : MotorSignal.StopFlight;
        if (wasSwimming != swimming)
            Signals |= swimming ? MotorSignal.StartSwim : MotorSignal.StopSwim;
    }
}
