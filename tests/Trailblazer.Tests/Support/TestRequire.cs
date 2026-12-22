using System;
using FixedMathSharp;
using GridForge.Spatial;
using GridForge.Grids;
using Xunit;

namespace Trailblazer.Tests;

internal static class TestRequire
{
    public static T NotNull<T>(T? value) where T : class
    {
        Assert.NotNull(value);
        return value;
    }

    public static T NotNull<T>(T? value) where T : struct
    {
        Assert.True(value.HasValue);
        return value.Value;
    }

    public static T Created<T>(bool success, T? value) where T : class
    {
        Assert.True(success);
        return NotNull(value);
    }

    public static T OfType<T>(object? value) where T : class
    {
        return Assert.IsType<T>(value);
    }

    public static (TFirst First, TSecond Second) Created<TFirst, TSecond>(
        bool success,
        TFirst? first,
        TSecond? second)
        where TFirst : class
        where TSecond : class
    {
        Assert.True(success);
        return (NotNull(first), NotNull(second));
    }

    // Foreign GridForge bodies can collide with a navigation ID without a second controller.
    public static IVoxelOccupant RegisterHostBody(TrailblazerWorldContext context, Vector3d position, Guid id)
    {
        var body = new HostBody(id, position);
        var (grid, voxel) = GridAndVoxelAt(context, position);
        Assert.True(grid.TryAddVoxelOccupant(voxel, body));
        return body;
    }

    private sealed record HostBody(Guid GlobalId, Vector3d Position) : IVoxelOccupant
    {
        public byte OccupantGroupId => 0;
    }

    public static Voxel VoxelAt(TrailblazerWorldContext context, Vector3d position)
    {
        return Created(context.World.TryGetVoxel(position, out Voxel? voxel), voxel);
    }

    public static VoxelGrid Grid(TrailblazerWorldContext context, ushort gridIndex)
    {
        return Created(context.World.TryGetGrid(gridIndex, out VoxelGrid? grid), grid);
    }

    public static (VoxelGrid Grid, Voxel Voxel) GridAndVoxelAt(
        TrailblazerWorldContext context,
        Vector3d position)
    {
        return Created(
            context.World.TryGetGridAndVoxel(position, out VoxelGrid? grid, out Voxel? voxel),
            grid,
            voxel);
    }
}
