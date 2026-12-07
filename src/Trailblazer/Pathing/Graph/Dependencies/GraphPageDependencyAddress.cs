//=======================================================================
// GraphPageDependencyAddress.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>Names a map-local page or the map publication proving unslotted coverage.</summary>
internal readonly struct GraphPageDependencyAddress
{
    // A slot is an int divided by the page size, so it cannot address this entry.
    internal const int UnslottedCoveragePage = int.MaxValue;

    internal GraphPageDependencyAddress(string mapId, int pageIndex)
    {
        MapId = mapId;
        PageIndex = pageIndex;
    }

    internal string MapId { get; }

    internal int PageIndex { get; }
}
