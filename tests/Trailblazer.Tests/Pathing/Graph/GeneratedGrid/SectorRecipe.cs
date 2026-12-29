using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using FixedMathSharp;
using FixedMathSharp.Random;
using GridForge.Configuration;
using GridForge.Generation;
using GridForge.Grids.Storage;
using GridForge.Spatial;

namespace Trailblazer.Tests.Pathing.Graph.GeneratedGrid;

/// <summary>Reproduces GridForge's seed-42 host volume recipe v1 and verifies its physical cells.</summary>
internal static class SectorRecipe
{
    private const ulong Seed = 42;
    private const int Width = 16;
    private const int Height = 7;
    private const int WorkLimit = 16_384;
    internal const int Middle = 1;
    internal static readonly VoxelIndex StandingAnchor = new(8, 1, 8);

    internal static GeneratedRegion Generate(int sector, bool blockNorthOpening = false)
    {
        var (sectorX, sectorZ, name, count, expectedWork, expectedHash) = sector switch
        {
            0 => (-1, -1, "sector/-1/-1", 123, 385, "5d8b76e5ae81cb39939ccf48a387c5fedd44d30e75a668f33623b676ade1e5ea"),
            Middle => (0, -1, "sector/0/-1", 303, 884, "b7e50334ef93762f8f82b3662558e4ffa39dac3cda5fb7ba6ab7c119fe3ca462"),
            2 => (0, 0, "sector/0/0", 231, 604, "f332f18beb54d9e8a9b3142afd46ea935497bebbb094cd4eef1c7581cea8233d"),
            _ => throw new ArgumentOutOfRangeException(nameof(sector))
        };

        // Use durable signed coordinates for generation, independent of GridWorld slots and load order.
        ulong walkerSeed = DeterministicRandom.FromWorldFeature(Seed, 5, unchecked((ulong)sectorZ)).NextU64();
        var status = RectangularWalker.Generate(walkerSeed, sectorX, Width, Width, new VoxelIndex(8, 0, 8),
            24, WorkLimit, WalkerExits.None, out var floor, out int work);
        if (RectangularWalker.AlgorithmVersion != 1 || status != WalkerStatus.Complete)
            throw new InvalidOperationException($"Walker v1 did not complete for {name}: {status}.");

        var cells = new HashSet<VoxelIndex>();
        foreach (var cell in floor)
            for (int y = 0; y < 3; y++)
                Visit(new VoxelIndex(cell.x, y, cell.z));

        int eastSeamZ = SeamOffset(3, -1, -1);
        int northSeamX = SeamOffset(4, 0, -1);
        // Each requested face starts at the standing anchor. Face order is west, east, south, north.
        if (sector == Middle)
            StampPassage(new VoxelIndex(0, 1, eastSeamZ), xFace: true);
        if (sector == 0)
            StampPassage(new VoxelIndex(15, 1, eastSeamZ), xFace: true);
        if (sector == 2)
            StampPassage(new VoxelIndex(northSeamX, 5, 0), xFace: false);
        if (sector == Middle)
            StampPassage(new VoxelIndex(northSeamX, 5, 15), xFace: false);

        VoxelIndex[] sorted = cells.ToArray();
        Array.Sort(sorted);
        string hash = HashCells(sorted);
        if (sorted.Length != count || work != expectedWork || !hash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Recipe mismatch for {name}: {sorted.Length} cells, {work} work, SHA-256 {hash}.");

        if (blockNorthOpening && sector == Middle)
        {
            sorted = sorted.Where(cell => cell.z != 15 || Math.Abs(cell.x - northSeamX) > 1 || cell.y < 4).ToArray();
            if (sorted.Length != count - 9)
                throw new InvalidOperationException("The north opening must have nine cells before removal.");
        }

        var origin = new Vector3d((sectorX + 1) * Width, 0, (sectorZ + 1) * Width);
        var configuration = new GridConfiguration(origin, origin + new Vector3d(Width - 1, Height - 1, Width - 1),
            layout: new GridLayout(GridStorageKind.Sparse));
        return new GeneratedRegion(name, configuration, sorted);

        void Visit(VoxelIndex index)
        {
            // The recipe charges attempted writes, including clipped and duplicate addresses.
            if (++work > WorkLimit)
                throw new InvalidOperationException($"Host recipe exceeded its work limit for {name}.");
            // Clipping and deduplication bound the fill to the 1,792 addresses in the domain.
            if ((uint)index.x < Width && (uint)index.y < Height && (uint)index.z < Width)
                cells.Add(index);
        }

        void StampPassage(VoxelIndex face, bool xFace)
        {
            VoxelIndex center = StandingAnchor;
            Stamp(center);
            MoveAxis(ref center.y, face.y);
            if (xFace)
            {
                MoveAxis(ref center.z, face.z);
                MoveAxis(ref center.x, face.x);
            }
            else
            {
                MoveAxis(ref center.x, face.x);
                MoveAxis(ref center.z, face.z);
            }

            void MoveAxis(ref int coordinate, int target)
            {
                int delta = Math.Sign(target - coordinate);
                while (coordinate != target)
                {
                    coordinate += delta;
                    Stamp(center);
                }
            }
        }

        void Stamp(VoxelIndex center)
        {
            for (int z = -1; z <= 1; z++)
                for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++)
                        Visit(new VoxelIndex(center.x + x, center.y + y, center.z + z));
        }
    }

    private static int SeamOffset(ulong axis, long lowerX, long lowerZ)
    {
        ulong xSeed = DeterministicRandom.FromWorldFeature(Seed, axis, unchecked((ulong)lowerX)).NextU64();
        ulong zSeed = DeterministicRandom.FromWorldFeature(xSeed, 0, unchecked((ulong)lowerZ)).NextU64();
        return 1 + (int)(zSeed % (Width - 2));
    }

    private static string HashCells(VoxelIndex[] cells)
    {
        var xyz = new byte[cells.Length * 3];
        for (int i = 0; i < cells.Length; i++)
        {
            xyz[i * 3] = checked((byte)cells[i].x);
            xyz[i * 3 + 1] = checked((byte)cells[i].y);
            xyz[i * 3 + 2] = checked((byte)cells[i].z);
        }

        return Convert.ToHexString(SHA256.HashData(xyz));
    }
}
