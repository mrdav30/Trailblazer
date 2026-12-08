using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Spatial;
using Trailblazer.Pathing;

namespace Trailblazer.Tests.Pathing.Graph.GeneratedGrid;

internal sealed record GeneratedRegion(string MapId, GridConfiguration Configuration, VoxelIndex[] Cells)
{
    internal long Generation { get; set; }

    // All fixture grids are unit rectangular lattices with BoundsMin at the first cell center.
    internal Vector3d Foot(VoxelIndex index, KinematicBodyShape shape) =>
        Configuration.BoundsMin + new Vector3d(index.x, index.y, index.z) - Vector3d.Up * (shape.Height * Fixed64.Half);
}
