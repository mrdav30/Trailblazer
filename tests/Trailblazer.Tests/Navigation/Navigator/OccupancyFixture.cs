using System;
using FixedMathSharp;
using GridForge.Grids;
using GridForge.Spatial;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <summary>Fills an empty voxel and returns one occupant to remove for a stationary retry.</summary>
internal sealed record OccupancyFixture(Guid GlobalId, Vector3d Position) : IVoxelOccupant
{
    public byte OccupantGroupId => 0;

    internal static OccupancyFixture Fill(VoxelGrid grid, Voxel voxel)
    {
        var first = Create(1);
        Assert.True(grid.TryAddVoxelOccupant(voxel, first));
        for (int i = 2; i <= GridOccupantManager.MaxOccupantCount; i++)
            Assert.True(grid.TryAddVoxelOccupant(voxel, Create(i)));
        Assert.False(voxel.HasVacancy);
        return first;

        OccupancyFixture Create(int id) => new(new Guid(id, 0, 0, new byte[8]), voxel.WorldPosition);
    }
}
