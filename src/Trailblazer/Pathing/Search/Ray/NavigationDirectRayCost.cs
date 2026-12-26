//=======================================================================
// NavigationDirectRayCost.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>Work charged by an unrestricted Solid ray to the requested goal.</summary>
internal readonly struct NavigationDirectRayCost
{
    internal readonly int Lookups;
    internal readonly int Edges;
    internal readonly int Legs;
    internal readonly int Intervals;
    internal readonly int Covered;
    internal readonly long Unions;

    internal NavigationDirectRayCost(NavigationWorkMeter meter)
    {
        Lookups = meter.LookupProbes;
        Edges = meter.EvaluatedEdges;
        Legs = meter.ConnectionLegs;
        Intervals = meter.TraceIntervals;
        Covered = meter.CoveredVoxelIntervals;
        Unions = meter.VolumeUnionChecks;
    }
}
