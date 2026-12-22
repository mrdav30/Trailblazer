//=======================================================================
// Navigator2D.HostMotion.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Accepts propulsion and physical evidence from a host in place of a motor.</content>
public abstract partial class Navigator2D
{
    private sealed class HostMotion
    {
        internal PlanarMotionFrame MotionFrame;
        internal NavigationPose2D Pose;
        internal Vector2d Velocity;
        internal Vector2d Facing = Vector2d.Right;
        internal TrekCondition2D Condition;
        internal Vector2d PreparedFacing;
        internal Vector2d Leg;
        internal bool Carried;
        internal Fixed64 InvDelta;
        internal Func<Vector2d, Vector2d>? Displacement;
    }

    private NavigationSupportStatus InitialSupport => _binding.Mode == NavigationMode2D.TopDown
        ? NavigationSupportStatus.NotApplicable : NavigationSupportStatus.Unavailable;

    /// <summary>Maps the suggested displacement to the host's requested travel for a motorless frame.</summary>
    /// <remarks>Called once before ordinary submission. Without guidance the suggestion is zero.
    /// A null callback accepts the suggestion. The host owns clearance for any deviation.</remarks>
    public Func<Vector2d, Vector2d>? HostDisplacement
    {
        get => _host?.Displacement;
        set
        {
            EnsureIdle();
            if (_host == null)
                throw new InvalidOperationException("Host propulsion requires a controller without a motor.");
            _host.Displacement = value;
        }
    }

    /// <summary>Samples at most one certified leg, then submits host propulsion and optional turning.</summary>
    /// <remarks>Omit the motor at construction. The distance limits guided travel in world units.
    /// Supply current flight permission for Gas. For nonzero side-view carry, set carried and
    /// include the actual carrier travel in the host's displacement.</remarks>
    public void PrepareHostFrameMotion(Fixed64 maxDistance, Vector2d? facing = null, bool canFly = false, bool carried = false)
    {
        EnsureIdle();
        if (_host == null)
            throw new InvalidOperationException("Use PrepareFrameMotion with an installed motor.");
        ChronicleGuard.ThrowIfArgumentOutOfRange(maxDistance < Fixed64.Zero, actualValue: null, nameof(maxDistance));
        RequireTurningFor(facing);
        if (facing.HasValue)
            ChronicleGuard.ThrowIfArgument(facing.Value == default
                | (_binding.Mode == NavigationMode2D.SideView & facing.Value.Y != Fixed64.Zero), nameof(facing));
        BeginPrepareFrame();
        try
        {
            var center = Pose.Center;
            _host.Carried = carried;
            _host.Leg = _steering?.SampleStep(maxDistance, canFly, carried) ?? center;
            var target = _host.Leg;
            if (_host.Displacement != null)
            {
                var movement = _host.Displacement(target - center);
                if (!Vector2d.TryAdd(center, movement, out target))
                    throw new OverflowException("Host displacement exceeds the representable plane.");
            }
            SubmitMotion(target, facing);
        }
        finally
        {
            if (!HasPreparedFrame)
                _steering?.ClearStep();
            Busy = false;
        }
    }

    private Vector2d ReconcileHost(in NavigationMotionResult2D result)
    {
        result.Validate(_binding.Mode);
        return PlanarMotion.AcceptedVelocity(Pose.Center, result.Accepted.Center, _host!.InvDelta, out _);
    }

    private void SetHostContact(in NavigationMotionResult2D result)
    {
        _host!.Condition = result.Condition;
        _steering?.SampleContact(result);
    }
}
