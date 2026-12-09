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
    public NavigationSupportStatus SupportStatus => Locomotion.SupportStatus;
    /// <summary>Gets the fresh physical witness, if available.</summary>
    public NavigationSupport2D? Support => Locomotion.Support;
    /// <summary>Gets whether the fresh support meets slope policy and the motor is not departing upward.</summary>
    public bool IsGrounded => Locomotion.IsGrounded;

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
        LocomotionProfileLifecycle.RequireClosedFrame(_context.IsFixedFrameOpen || _pending.HasValue);
        Locomotion.ApplyProfile(profile);
    }

    /// <summary>Samples support at the current pose without preparing motion or publishing occupancy.</summary>
    public void RefreshSupport()
    {
        EnsureIdle();
        object lifetime = _context.ClockLifetime;
        long frame = _context.FrameCount;
        long spawn = _context.World.SpawnToken;
        _busy = true;
        try
        {
            NavigationMotionResult2D result = ReadAcceptedMotion(null);
            ChronicleGuard.ThrowIfTrue(_context.IsDisposed || !ReferenceEquals(lifetime, _context.ClockLifetime)
                || frame != _context.FrameCount || spawn != _context.World.SpawnToken,
                message: "The support sample belongs to a different frame or lifetime.");
            ValidateMotionResult(result);
            ChronicleGuard.ThrowIfArgument(result.Accepted.Center != Pose.Center
                || result.Accepted.RotationRadians != Pose.RotationRadians, nameof(result),
                "Support refresh must sample the controller's accepted pose.");
            Locomotion.RefreshSupport(result, NavigationProfile.MinimumSupportNormalDot);
        }
        finally { _busy = false; }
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
        Locomotion.InvalidateSupport();
        ClearHostSupport();
    }

    private void ValidateInput(in NavigationInput2D input)
    {
        ChronicleGuard.ThrowIfArgument(input.Move is Vector2d move
            && Vector2d.CompareDistanceSquared(Vector2d.Zero, move, Vector2d.Zero, Vector2d.Right) > 0, nameof(input));
        ChronicleGuard.ThrowIfArgument(input.Facing == Vector2d.Zero, nameof(input));
        if (NavigationProfile.Mode == NavigationMode2D.SideView)
            ChronicleGuard.ThrowIfArgument(input.Move is Vector2d direction && direction.Y != Fixed64.Zero
                || input.Facing is Vector2d facing && facing.Y != Fixed64.Zero, nameof(input));
    }

    private NavigationPose2D PrepareMotorTarget(Vector2d center, in NavigationInput2D input, bool carrierSampled)
    {
        if (NavigationProfile.Mode == NavigationMode2D.TopDown)
            return Locomotion.PrepareTopDownTarget(center, Pose, input, _context.DeltaTime);

        center = Locomotion.PrepareSideViewCenter(center, Pose.Center, input, _context.DeltaTime,
            NavigationProfile.Capabilities, _sideViewStagePrepared);
        if (!_sideViewStagePrepared)
        {
            if (!carrierSampled)
                Locomotion.PreparedCarry = ReadCarrierDisplacement();
            center = Locomotion.ApplyPreparedCarry(center);
        }
        return new NavigationPose2D(center, Fixed64.Zero);
    }

    private Vector2d ReadCarrierDisplacement()
    {
        if (!IsGrounded || Support!.Value.Carrier is not NavigationCarrier2D carrier
            || !TryReadCarrierPose(carrier.StableId, carrier.Lifetime, out NavigationPose2D current)
            || (current.Center == carrier.Pose.Center && current.RotationRadians == carrier.Pose.RotationRadians))
            return Vector2d.Zero;
        if (!Vector2d.TryGetRelativeOffset(current.Center, carrier.LocalAnchor, current.RotationRadians,
            carrier.Pose.Center, carrier.LocalAnchor, carrier.Pose.RotationRadians, out var carry))
            throw new OverflowException("The carrier displacement is outside the representable plane.");
        return carry;
    }

    private void ValidateMotionResult(in NavigationMotionResult2D result)
    {
        result.Validate();
        ChronicleGuard.ThrowIfArgument(NavigationProfile.Mode == NavigationMode2D.TopDown
            ? result.SupportStatus != NavigationSupportStatus.NotApplicable
            : result.SupportStatus == NavigationSupportStatus.NotApplicable || result.Accepted.RotationRadians != Fixed64.Zero,
            nameof(result));
    }
}
