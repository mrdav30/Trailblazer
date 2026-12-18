//=======================================================================
// NavMotorEvents.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>
/// Defines host interaction hooks for the <see cref="NavMotor"/>.
/// These members are state notifications rather than behavior-gating query seams.
/// </summary>
public class NavMotorEvents
{
    /// <summary>
    /// Raised during finalization when the host accepts a breach into Gas.
    /// </summary>
    public Action? OnStartWaterBreach { get; set; } = null;

    /// <summary>
    /// Raised when an airborne jump ends in liquid, including contact at the surface.
    /// </summary>
    public Action? OnStopWaterBreach { get; set; } = null;

    /// <summary>
    /// Raised during finalization after a ground jump, extra launch or climb detach is accepted.
    /// The duration applies to subsequent ground checks. Use <see cref="NavMotor.HasPendingLaunch"/>
    /// to evaluate separation during the current probe.
    /// </summary>
    public Action<Fixed64>? OnStartJump { get; set; } = null;

    /// <summary>
    /// Event triggered when the scout stops jumping, typically after reaching the apex or landing.
    /// </summary>
    public Action? OnStopJump { get; set; } = null;

    /// <summary>
    /// Event triggered when the scout lands after a jump or fall (but not a water breach).
    /// </summary>
    public Action? OnLandedFall { get; set; } = null;

    /// <summary>
    /// Event triggered when the scout begins drowning due to prolonged underwater exposure.
    /// The provided value represents the duration the scout has been underwater before drowning.
    /// </summary>
    public Action<Fixed64>? OnDrowning { get; set; } = null;

    /// <summary>
    /// Event triggered when the scout begins falling.
    /// </summary>
    public Action? OnStartFall { get; set; } = null;

    /// <summary>
    /// Reports a newly committed grip after flight and any active jump hold have ended.
    /// </summary>
    public Action<ClimbAffordanceSnapshot>? OnStartClimb { get; set; } = null;

    /// <summary>
    /// Reports a committed release, completed mantle, accepted detach or loss of climb capability.
    /// </summary>
    public Action? OnStopClimb { get; set; } = null;

    /// <summary>
    /// Reports the first committed mantle step, even if the host blocked its motion.
    /// </summary>
    public Action? OnStartMantle { get; set; } = null;

    /// <summary>
    /// Reports lost grip or mantle clearance at commit, before the stop notification.
    /// </summary>
    public Action? OnClimbSlip { get; set; } = null;

    /// <summary>
    /// Event triggered when the scout stops falling and lands.
    /// The event provides the height from which the scout fell.
    /// </summary>
    public Action<Fixed64>? OnStopFall { get; set; } = null;

    /// <summary>
    /// Event triggered when the scout reaches the maximum allowable fall height.
    /// </summary>
    public Action? OnMaxFallHeightReached { get; set; } = null;
}
