using GridForge.Grids;
using GridForge.Spatial;
using Xunit;

namespace Trailblazer.Gravitas.Tests.Support;

internal static class GravitasOccupancyAssertions
{
    internal static void AssertHandoff(GridWorld world, IVoxelOccupant actor, VoxelIndex start, VoxelIndex accepted,
        bool crossScanCells)
    {
        var occupied = Assert.Single(GridOccupantManager.GetOccupiedIndices(world, actor));
        Assert.Equal(accepted, occupied.VoxelIndex);
        Assert.True(world.TryGetGrid(occupied, out var grid));
        Assert.Equal(crossScanCells, grid!.GetScanCellKey(start) != grid.GetScanCellKey(accepted));
        Assert.True(grid.TryGetScanCell(accepted, out var current));
        Assert.True(GridOccupantManager.TryGetOccupancyTicket(world, actor, occupied, out var ticket));
        Assert.True(current!.TryGetOccupantAt(occupied, ticket, out var resident));
        Assert.Same(actor, resident);
        if (crossScanCells && grid.TryGetScanCell(start, out var previous))
            Assert.DoesNotContain(actor, previous!.GetOccupants());
    }
}
