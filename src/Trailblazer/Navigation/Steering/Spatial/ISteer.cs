//=======================================================================
// ISteer.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <summary>
/// Supplies a spatial steering session with the actor's last accepted state.
/// </summary>
/// <remarks>
/// A route needs no grid registration. To let other agents discover this actor, register
/// an <see cref="ISteeringNeighbor"/> with the same ID at the accepted position.
/// </remarks>
public interface ISteer
{
    /// <summary>The actor's stable, nonempty identity in its world.</summary>
    Guid GlobalId { get; }

    /// <summary>The accepted world-space root position, before subtracting the profile's foot offset.</summary>
    Vector3d Position { get; }

    /// <summary>
    /// The current simulation velocity of the object in world units per second.
    /// </summary>
    Vector3d Velocity { get; }

    /// <summary>
    /// The current movement speed in world units per second, derived from the magnitude of the velocity.
    /// </summary>
    Fixed64 Speed { get; }

    /// <summary>
    /// The current simulation acceleration in world units per second squared, based on fixed-step velocity change.
    /// </summary>
    Vector3d Acceleration { get; }

    /// <summary>
    /// Minimum speed the agent must maintain to avoid being considered stuck.
    /// </summary>
    Fixed64 StuckThresholdSpeed { get; }

    /// <summary>
    /// Gets the exact navigation profile that defines the actor's foot offset and radius.
    /// </summary>
    NavigationAgentProfile NavigationProfile { get; }
}
