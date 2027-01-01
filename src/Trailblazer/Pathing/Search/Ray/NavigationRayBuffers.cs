//=======================================================================
// NavigationRayBuffers.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Grids;
using SwiftCollections;

namespace Trailblazer.Pathing;

/// <summary>Reusable trace storage for one admitted search or an independent ray.</summary>
internal readonly struct NavigationRayBuffers
{
    internal NavigationRayBuffers(int mapCapacity, int coveredAddressCapacity, int traceIntervalCapacity)
    {
        TraceScratch = new GridTraceIntervalScratch(mapCapacity, coveredAddressCapacity);
        TraceIntervals = new SwiftList<GridTraceInterval>(traceIntervalCapacity);
        BodyTraceCells = new SwiftList<GridNavigationBodyTraceCell>(coveredAddressCapacity);
        BodyTraceScratch = new GridNavigationBodyTraceScratch(
            mapCapacity,
            coveredAddressCapacity);
        ChainRecords = traceIntervalCapacity == 0
            ? Array.Empty<NavigationRayChainRecord>()
            : new NavigationRayChainRecord[traceIntervalCapacity];
    }

    internal GridTraceIntervalScratch TraceScratch { get; }

    internal SwiftList<GridTraceInterval> TraceIntervals { get; }

    internal SwiftList<GridNavigationBodyTraceCell> BodyTraceCells { get; }

    internal GridNavigationBodyTraceScratch BodyTraceScratch { get; }

    internal NavigationRayChainRecord[] ChainRecords { get; }
}
