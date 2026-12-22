//=======================================================================
// INavigate.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;

namespace Trailblazer.Navigation;

/// <summary>
/// Combines spatial steering input and a discoverable body with a controller's pose.
/// </summary>
public interface INavigate : ISteer, ISteeringNeighbor
{
    // A controller exposes the same accepted actor to both contracts.
    /// <inheritdoc cref="ISteer.GlobalId"/>
    new Guid GlobalId { get; }

    /// <inheritdoc cref="ISteer.Position"/>
    new Vector3d Position { get; }

    /// <inheritdoc cref="ISteer.Velocity"/>
    new Vector3d Velocity { get; }

    /// <summary>
    /// The last world position of the object.
    /// </summary>
    Vector3d LastPosition { get; }

    /// <summary>
    /// The object's authoritative simulation rotation in world space, before host presentation smoothing.
    /// </summary>
    FixedQuaternion Rotation { get; }

    /// <summary>
    /// The direction the object is currently facing.
    /// </summary>
    Vector3d Forward { get; }
}
