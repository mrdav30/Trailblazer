//=======================================================================
// Navigator2D.Motor.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Stages native motor intent and publishes support only at accepted poses.</content>
public abstract partial class Navigator2D
{
    /// <summary>Gets the bound body geometry and navigation permissions.</summary>
    public NavigationAgentProfile2D NavigationProfile { get; private set; }
    /// <summary>Gets the status of the most recently committed physical support sample.</summary>
    public NavigationSupportStatus SupportStatus => _motor.CurrentState.SupportStatus;
    /// <summary>Gets the fresh physical witness, if available.</summary>
    public NavigationSupport2D? Support => _motor.CurrentState.Support;
    /// <summary>Gets whether the fresh support meets slope policy and the motor is not departing upward.</summary>
    public bool IsGrounded => _motor.IsGrounded;

    /// <summary>Replaces the tuning used by this actor's native locomotion on subsequent frames.</summary>
    /// <remarks>
    /// Call after the context's late step and before its next fixed step, or before the first frame.
    /// Accepted motion, spent jump allowance, support, guidance, and pending authored actions are preserved.
    /// </remarks>
    /// <exception cref="InvalidOperationException">A fixed frame, pending motion, or controller operation is in progress.</exception>
    /// <exception cref="ArgumentException">The settings are incompatible with the actor's planar mode.</exception>
    public void SetLocomotionProfile(LocomotionProfile2D profile)
    {
        EnsureAvailable();
        _motor.ReplaceProfile(profile);
    }

    /// <summary>Samples support and water at the current pose without advancing breath time or publishing occupancy.</summary>
    public void RefreshSupport()
    {
        EnsureIdle();
        var epoch = _motor.CaptureFrame();
        _motor.NavigatorBusy = true;
        try
        {
            NavigationMotionResult2D result = ReadAcceptedMotion(null);
            ChronicleGuard.ThrowIfTrue(!_motor.IsCurrentFrame(epoch),
                message: "The support sample belongs to a different frame or lifetime.");
            _motor.RefreshContact(result);
        }
        finally { _motor.NavigatorBusy = false; }
    }

    /// <summary>Reads the live pose of the exact carrier registration. A failed lookup suppresses carry.</summary>
    protected virtual bool TryReadCarrierPose(int stableId, long lifetime, out NavigationPose2D pose)
    {
        pose = default;
        return false;
    }

    /// <summary>Releases cached host support when navigation invalidates its support sample.</summary>
    /// <remarks>Release references synchronously. Overrides must avoid exceptions, physics mutations, and notifications.</remarks>
    protected virtual void ClearHostSupport() { }

    private void InvalidateSupport()
    {
        _motor.CurrentState.Reset(_motor.Mode);
        ClearHostSupport();
    }

    private NavigationPose2D PrepareMotorTarget(Vector2d center, in TrekRequest2D input, bool carrierSampled)
    {
        var target = _motor.PrepareTarget(center, input, _sideViewStagePrepared, _hasIntent);
        if (input.Move.HasValue && _motor.Handler.Move.IsEnabled)
            ResetGuidance();
        if (NavigationProfile.Mode == NavigationMode2D.TopDown || _sideViewStagePrepared)
            return target;

        // Free motion checks its native target before host I/O. A rejected guide already sampled carry.
        if (!carrierSampled)
            _motor.PreparedCarry = ReadCarrierDisplacement();
        return new NavigationPose2D(_motor.ApplyPreparedCarry(target.Center), target.RotationRadians);
    }

    private Vector2d ReadCarrierDisplacement()
    {
        if (!IsGrounded || !_motor.Handler.Platform!.IsEnabled || Support!.Value.Carrier is not NavigationCarrier2D carrier
            || !TryReadCarrierPose(carrier.StableId, carrier.Lifetime, out NavigationPose2D current))
            return Vector2d.Zero;
        return NavMotor2D.GetCarrierDisplacement(carrier, current);
    }
}
