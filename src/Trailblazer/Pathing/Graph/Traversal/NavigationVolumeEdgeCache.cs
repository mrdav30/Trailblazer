//=======================================================================
// NavigationVolumeEdgeCache.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;

namespace Trailblazer.Pathing;

/// <summary>Reuses completed centered volume checks within one Flow build.</summary>
internal sealed class NavigationVolumeEdgeCache
{
    // Four entries per bucket keep collisions bounded. Eviction changes only
    // physical work, never the candidate sequence or its reported charges.
    private const int Ways = 4;
    private readonly Entry[] _entries;
    private long _generation = 1;

    private struct Entry
    {
        internal long Generation;
        internal NavigationMediumStateRef Source;
        internal int Ordinal;
        internal Fixed64 Cost;
        internal NavigationTraversalEvaluationStatus Status;
        internal int Lookups;
        internal int Covered;

        internal readonly bool Matches(long generation, NavigationMediumStateRef source, int ordinal) =>
            Generation == generation && Ordinal == ordinal && Source.Equals(source);
    }

    private NavigationVolumeEdgeCache(int capacity) => _entries = new Entry[capacity];

    // The workspace supplies half its power-of-two hash table size.
    internal static NavigationVolumeEdgeCache? Create(int capacity) =>
        capacity < Ways ? null : new NavigationVolumeEdgeCache(capacity);

    internal void Reset() => _generation = NavigationGenerationCounter.Advance(
        _generation, "Flow volume edge generation exhausted.");

    internal bool TryReplay(NavigationMediumStateRef source, int ordinal, NavigationWorkMeter meter,
        out NavigationTraversalEvaluationStatus status, out Fixed64 cost)
    {
        foreach (ref readonly Entry entry in Bucket(source, ordinal))
        {
            if (!entry.Matches(_generation, source, ordinal))
                continue;

            // If only part fits, run the trace to preserve its first failure
            // and partial debits. The caller still charges the edge and slice.
            if (entry.Lookups > meter.RemainingLookupProbes || entry.Covered > meter.RemainingCoveredVoxelIntervals)
                break;
            meter.TryConsumeLookupProbes(entry.Lookups);
            meter.TryConsumeCoveredVoxelIntervals(entry.Covered);
            meter.RecordVolumeUnionCheck();
            status = entry.Status;
            cost = entry.Cost;
            return true;
        }
        status = default;
        cost = default;
        return false;
    }

    internal void Remember(NavigationMediumStateRef source, int ordinal, NavigationTraversalEvaluationStatus status,
        Fixed64 cost, int lookups, int covered)
    {
        Span<Entry> entries = Bucket(source, ordinal);
        entries[..^1].CopyTo(entries[1..]);
        entries[0] = new Entry
        {
            Generation = _generation, Source = source, Ordinal = ordinal,
            Cost = cost, Status = status, Lookups = lookups, Covered = covered
        };
    }

    // On a pinned graph the source (including medium) and canonical outgoing
    // ordinal identify the directed edge, including rejected candidates and seams.
    private Span<Entry> Bucket(NavigationMediumStateRef source, int ordinal)
    {
        int bucket = unchecked(source.GetHashCode() + ordinal) & (_entries.Length / Ways - 1);
        return _entries.AsSpan(bucket * Ways, Ways);
    }
}
