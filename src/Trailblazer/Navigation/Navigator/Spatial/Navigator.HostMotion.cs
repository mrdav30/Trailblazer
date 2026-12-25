//=======================================================================
// Navigator.HostMotion.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Navigation.Steering;

namespace Trailblazer.Navigation;

/// <content>Converts motorless intent into one host-resolved step.</content>
public abstract partial class Navigator
{
    /// <summary>Maps suggested travel to the requested displacement for a motorless actor.</summary>
    /// <remarks>
    /// Both vectors are world displacements for this fixed step. A null callback accepts the suggestion.
    /// Called once per ordinary step, including zero travel. The host owns clearance for the chosen path.
    /// Supply a distance to <see cref="Simulate(Fixed64)"/> for a nonzero suggestion.
    /// The binding is transient and cleared on reset or reinitialization.
    /// </remarks>
    public Func<Vector3d, Vector3d>? SelectHostDisplacement
    {
        get => _host?.Displacement;
        set
        {
            Steering?.RequireOutsideSampling();
            RequireIdleGuidance();
            if (_host == null)
                throw new InvalidOperationException("Host propulsion requires an initialized controller without a motor.");
            _host.Displacement = value;
        }
    }

    // A motor already stamps its prepared travel. Allocate equivalent
    // storage only when the host supplies that travel directly.
    private sealed class HostMotion
    {
        internal NavigatorFrame Frame;
        internal Func<Vector3d, Vector3d>? Displacement;
    }

    private HostMotion? _host;

    /// <summary>Suggests up to <paramref name="maxDistance"/> world units for one motorless step.</summary>
    /// <remarks>
    /// Pass speed times the fixed timestep once. The current manual or guided direction supplies
    /// the heading and throttle. Guidance stops at the sampled approach point. The suggestion
    /// is zero while waiting or holding an action. Use <see cref="SelectHostDisplacement"/> to
    /// change the request before host resolution. A spatial heading alone does not certify clearance.
    /// </remarks>
    public virtual void Simulate(Fixed64 maxDistance)
    {
        RequireReadyForMotion();
        if (_host == null)
            throw new InvalidOperationException("Use Simulate() with an installed motor.");
        ChronicleGuard.ThrowIfArgumentOutOfRange(maxDistance < Fixed64.Zero, actualValue: null, nameof(maxDistance));
        PrepareFrame(null, maxDistance);
    }

    private void PrepareHostMotion(in NavigatorFrame frame, Fixed64 maxDistance)
    {
        _host!.Frame = frame;
        // A zero budget still reaches the host selector and the virtual displacement hook.
        var suggested = maxDistance == Fixed64.Zero ? default
            : IsGuided ? Steering!.PrepareDisplacement(maxDistance)
            : NavSteering.SuggestDisplacement(_frameRequest.Direction, maxDistance, FootPosition, null);
        var travel = _host.Displacement?.Invoke(suggested) ?? suggested;
        if (!Vector3d.TryAdd(Position, travel, out _))
            throw new OverflowException("Host displacement exceeds the representable volume.");
        AddLocomotionDisplacement(travel);
    }
}
