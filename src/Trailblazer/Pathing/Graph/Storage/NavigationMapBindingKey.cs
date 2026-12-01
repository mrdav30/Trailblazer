//=======================================================================
// NavigationMapBindingKey.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Configuration;

namespace Trailblazer.Pathing;

/// <summary>Identifies a map binding by its expected geometry and optional registration name.</summary>
internal readonly struct NavigationMapBindingKey : IEquatable<NavigationMapBindingKey>
{
    internal readonly GridConfigurationKey Geometry;
    internal readonly string? GridName;

    internal NavigationMapBindingKey(GridConfigurationKey geometry, string? gridName)
    {
        Geometry = geometry;
        GridName = gridName;
    }

    public bool Equals(NavigationMapBindingKey other) =>
        Geometry.Equals(other.Geometry) && string.Equals(GridName, other.GridName, StringComparison.Ordinal);

    public static implicit operator NavigationMapBindingKey(GridConfigurationKey geometry) => new(geometry, null);
}
