//=======================================================================
// NeighborScan.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Grids;
using GridForge.Spatial;
using SwiftCollections;
using SwiftCollections.Pool;

namespace Trailblazer.Navigation.Steering;

/// <summary>Loans one exclusive GridForge workspace per active scan, regardless of crowd size.</summary>
internal sealed class NeighborScan<T> : IDisposable where T : class, IVoxelOccupant
{
    private static readonly SwiftObjectPool<NeighborScan<T>> Pool = new(() => new NeighborScan<T>());

    internal readonly SwiftList<OccupantHit<T>> Hits = new();
    internal readonly GridScanScratch Scratch = new();

    private NeighborScan() { }

    internal static NeighborScan<T> Rent() => Pool.Rent();

    public void Dispose()
    {
        // Neither the last world's cells nor its actors should survive in the pool.
        Hits.Clear();
        Scratch.Clear();
        Pool.Release(this);
    }
}
