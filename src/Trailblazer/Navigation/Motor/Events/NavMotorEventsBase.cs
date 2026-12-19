//=======================================================================
// NavMotorEventsBase.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Receives movement notifications after the owning motor and controller publish accepted state.</summary>
/// <typeparam name="TGrip">The host's climb sample in the motor's native coordinates.</typeparam>
/// <remarks>Callbacks run synchronously in declaration order. A throwing callback ends delivery.
/// Do not retry the committed frame. Keep input changes for a future step.</remarks>
public abstract class NavMotorEventsBase<TGrip> where TGrip : struct
{
    internal NavMotorEventsBase() { }

    /// <summary>Reports loss of powered flight, including a landing or entry into water.</summary>
    public Action? OnStopFlight { get; set; }

    /// <summary>Reports the end of active swimming, even if the actor remains in liquid.</summary>
    public Action? OnStopSwim { get; set; }

    /// <summary>Reports a lost grip or rejected continuation before the climb stops.</summary>
    public Action? OnClimbSlip { get; set; }

    /// <summary>Reports the first committed mantle step, including a blocked first step.</summary>
    public Action? OnStartMantle { get; set; }

    /// <summary>Reports a released grip, completed exit, accepted detach or loss of climb control.</summary>
    public Action? OnStopClimb { get; set; }

    /// <summary>Reports a spent airborne jump ending in water, regardless of its launch source.</summary>
    public Action? OnStopWaterBreach { get; set; }

    /// <summary>Reports the end of a jump on leaving the air for a dry surface.</summary>
    public Action? OnStopJump { get; set; }

    /// <summary>Reports a dry landing from the air without a spent jump.</summary>
    public Action? OnLandedFall { get; set; }

    /// <summary>Reports the positive accepted drop on landing. Use this height after fall state clears.</summary>
    public Action<Fixed64>? OnStopFall { get; set; }

    /// <summary>Reports the first accepted step of powered flight, including a hover.</summary>
    public Action? OnStartFlight { get; set; }

    /// <summary>Reports the first accepted step of active swimming. Passive immersion alone does not qualify.</summary>
    public Action? OnStartSwim { get; set; }

    /// <summary>Reports a new grip with the host sample that established it.</summary>
    public Action<TGrip>? OnStartClimb { get; set; }

    /// <summary>Reports a breach accepted across the liquid surface.</summary>
    public Action? OnStartWaterBreach { get; set; }

    /// <summary>Reports an accepted ordinary or detach launch with the suggested ground-probe delay in seconds.</summary>
    public Action<Fixed64>? OnStartJump { get; set; }

    /// <summary>Reports the first committed step of a fall.</summary>
    public Action? OnStartFall { get; set; }

    /// <summary>Reports every continuing fall step strictly beyond the configured height limit.</summary>
    public Action? OnMaxFallHeightReached { get; set; }

    /// <summary>Reports each qualifying wet step with the accumulated exposure time in seconds.</summary>
    public Action<Fixed64>? OnDrowning { get; set; }

    internal bool IsDispatching { get; private set; }

    internal void RequireIdle() =>
        ChronicleGuard.ThrowIfTrue(IsDispatching, message: "Cannot change or reenter the actor during notification.");

    internal void Dispatch(in MotorNotifications notifications, in TGrip grip)
    {
        if (notifications.Signals == MotorSignal.None)
            return;

        // The batch lives on the caller's stack. A failure cannot enqueue work for the next frame.
        IsDispatching = true;
        try
        {
            notifications.Send(MotorSignal.StopFlight, OnStopFlight);
            notifications.Send(MotorSignal.StopSwim, OnStopSwim);
            notifications.Send(MotorSignal.ClimbSlip, OnClimbSlip);
            notifications.Send(MotorSignal.StartMantle, OnStartMantle);
            notifications.Send(MotorSignal.StopClimb, OnStopClimb);
            notifications.Send(MotorSignal.StopWaterBreach, OnStopWaterBreach);
            notifications.Send(MotorSignal.StopJump, OnStopJump);
            notifications.Send(MotorSignal.LandedFall, OnLandedFall);
            notifications.Send(MotorSignal.StopFall, OnStopFall, notifications.FallHeight);
            notifications.Send(MotorSignal.StartFlight, OnStartFlight);
            notifications.Send(MotorSignal.StartSwim, OnStartSwim);
            notifications.Send(MotorSignal.StartClimb, OnStartClimb, grip);
            notifications.Send(MotorSignal.StartWaterBreach, OnStartWaterBreach);
            notifications.Send(MotorSignal.StartJump, OnStartJump, notifications.JumpDuration);
            notifications.Send(MotorSignal.StartFall, OnStartFall);
            notifications.Send(MotorSignal.MaxFallHeightReached, OnMaxFallHeightReached);
            notifications.Send(MotorSignal.Drowning, OnDrowning, notifications.UnderwaterTimer);
        }
        finally
        {
            IsDispatching = false;
        }
    }
}
