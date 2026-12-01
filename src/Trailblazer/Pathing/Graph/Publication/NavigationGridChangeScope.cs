//=======================================================================
// NavigationGridChangeScope.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Configuration;

namespace Trailblazer.Pathing;

/// <summary>Identifies one configuration-local GridForge change scope and its observed generation.</summary>
internal readonly struct NavigationGridChangeScope : IEquatable<NavigationGridChangeScope>
{
    internal NavigationGridChangeScope(in NavigationGridGenerationIdentity generation)
        : this(generation.ConfigurationKey, generation.WorldSpawnToken, generation.GridIndex, generation.GridSpawnToken)
    {
    }

    internal NavigationGridChangeScope(
        GridConfigurationKey configurationKey,
        long worldSpawnToken,
        ushort gridIndex,
        long gridSpawnToken,
        string? mapId = null)
    {
        ConfigurationKey = configurationKey;
        WorldSpawnToken = worldSpawnToken;
        GridIndex = gridIndex;
        GridSpawnToken = gridSpawnToken;
        MapId = mapId;
    }

    internal GridConfigurationKey ConfigurationKey { get; }

    internal long WorldSpawnToken { get; }

    internal ushort GridIndex { get; }

    internal long GridSpawnToken { get; }

    // Committed GridForge events cover the geometry. A deferred named baseline belongs to one map.
    internal string? MapId { get; }

    internal bool Covers(GridConfigurationKey key, string? mapId) =>
        ConfigurationKey.Equals(key) && (MapId == null || MapId == mapId);

    public bool Equals(NavigationGridChangeScope other) =>
        ConfigurationKey.Equals(other.ConfigurationKey) && MapId == other.MapId;

    public override int GetHashCode() => ConfigurationKey.GetHashCode();
}
