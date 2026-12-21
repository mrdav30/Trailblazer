//=======================================================================
// Navigator2D.Motor.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Stages native motor intent and publishes support only at accepted poses.</content>
public abstract partial class Navigator2D
{
    /// <summary>Gets the bound body geometry and navigation permissions.</summary>
    public NavigationAgentProfile2D NavigationProfile => _actor.Profile;
    /// <summary>Gets the status of the most recently committed physical support sample.</summary>
    public NavigationSupportStatus SupportStatus => _motor?.CurrentState.SupportStatus ?? _host!.Condition.SupportStatus;
    /// <summary>Gets the fresh physical witness, if available.</summary>
    public NavigationSupport2D? Support => _motor != null ? _motor.CurrentState.Support : _host!.Condition.Support;
    /// <summary>Gets whether the fresh support meets slope policy and the motor is not departing upward.</summary>
    public bool IsGrounded => _motor?.IsGrounded ?? _host!.Condition.HasWalkableSupport(NavigationProfile.MinimumSupportNormalDot);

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
        Motor.ReplaceProfile(profile);
    }

    /// <summary>Samples support and water at the current pose without advancing breath time or publishing occupancy.</summary>
    public void RefreshSupport()
    {
        EnsureIdle();
        var epoch = NavigatorFrame.Capture(_context);
        Busy = true;
        try
        {
            NavigationMotionResult2D result = ReadAcceptedMotion(null);
            ChronicleGuard.ThrowIfTrue(!epoch.IsCurrent(_context),
                message: "The support sample belongs to a different frame or lifetime.");
            if (_motor == null)
            {
                result.ValidateRefresh(_binding.Mode, Pose);
                SetHostContact(result);
            }
            else
            {
                _motor.RefreshContact(result);
                _steering?.SetSupport(IsGrounded, Support);
            }
        }
        finally { Busy = false; }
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
        if (_motor != null)
            _motor.CurrentState.Reset(_motor.Mode);
        else
            _host!.Condition = new TrekCondition2D(InitialSupport);
        ClearHostSupport();
    }

    // Let the existing motor choose travel along the sampled leg, including gradual acceleration.
    private readonly struct MotorTravel : IPlanarTravel
    {
        private readonly NavMotor2D _motor;
        private readonly TrekRate _rate;
        private readonly Fixed64 _delta;

        internal MotorTravel(NavMotor2D motor, TrekRate rate, Fixed64 delta) =>
            (_motor, _rate, _delta) = (motor, rate, delta);

        public Fixed64 GetDistance(Vector2d delta, Fixed64 length) =>
            _motor.PrepareGuideDistance(delta, length, _delta, _rate);
    }

    private Vector2d PrepareMotorTarget(Vector2d center, in TrekRequest2D input, bool carrierSampled)
    {
        var target = _motor!.PrepareTarget(center, input, _steering?.SideViewStagePrepared == true, _steering?.HasIntent == true);
        if (input.Move.HasValue && _motor.Handler.Move.IsEnabled)
            _steering?.ResetGuidance();
        if (NavigationProfile.Mode == NavigationMode2D.TopDown || _steering?.SideViewStagePrepared == true)
            return target;

        // Free motion checks its native target before host I/O. A rejected guide already sampled carry.
        if (!carrierSampled)
            _motor.PreparedCarry = ReadCarrierDisplacement();
        return _motor.ApplyPreparedCarry(target);
    }

    private Vector2d ReadCarrierDisplacement()
    {
        if (!IsGrounded || !_motor!.Handler.Platform!.IsEnabled || Support!.Value.Carrier is not NavigationCarrier2D carrier
            || !TryReadCarrierPose(carrier.StableId, carrier.Lifetime, out NavigationPose2D current))
            return Vector2d.Zero;
        return NavMotor2D.GetCarrierDisplacement(carrier, current);
    }
}
